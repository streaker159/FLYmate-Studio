using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FlightStudio.Core.Diagnostics;
using FlightStudio.Core.Simulator;
using FlightStudio.Core.Telemetry;
using Microsoft.FlightSimulator.SimConnect;

namespace FlightStudio.SimConnectAdapter;

/// <summary>
/// Live MSFS 2024 connection via the official SimConnect SDK (spec §3).
///
/// Threading: ALL SimConnect calls happen on one dedicated background thread.
/// The managed wrapper is driven by a Win32 event handle + ReceiveMessage() loop,
/// so no window message pump is required. Consumers receive events on that
/// thread and must marshal to their own context (the WPF dashboard already does).
///
/// Resilience: retries while the simulator is not running, detects simulator
/// quit (OnRecvQuit) and automatically returns to the retry loop.
/// </summary>
public sealed class SimConnectClient : ISimulatorClient
{
    private const string AppName = "FLYmate Studio";
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);

    public string Name => "MSFS 2024 (SimConnect)";

    public SimulatorConnectionState ConnectionState { get; private set; } = SimulatorConnectionState.Disconnected;

    public TelemetrySnapshot? Latest { get; private set; }

    public string? LastError { get; private set; }

    public event EventHandler<SimulatorConnectionState>? ConnectionStateChanged;
    public event EventHandler<TelemetrySnapshot>? TelemetryReceived;

    private Thread? _thread;
    private CancellationTokenSource? _cts;
    private EventWaitHandle? _simEvent;

    // Actions queued from other threads, executed on the SimConnect thread.
    private readonly ConcurrentQueue<Action<SimConnect>> _pendingActions = new();

    // MSFS CAMERA STATE values for views 1-5: cockpit, external, drone, fixed, environment.
    private static readonly int[] CameraStates = [2, 3, 4, 5, 6];

    // Active flight plan (departure/destination) read from the simulator.
    private volatile ActiveFlightPlan? _plan;
    private DateTimeOffset? _liftoffUtc;
    private bool _wasOnGround = true;
    private string? _planFilePath;
    private DateTime _planFileTime;

    // MSFS 2024 writes the World Map flight plan here even when SimConnect does not
    // announce it (verified on the Microsoft Store edition, 2026-11-04).
    private static readonly string[] FallbackPlanPaths =
    [
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Packages\Microsoft.Limitless_8wekyb3d8bbwe\LocalState\MISSIONS\Custom\CustomFlight\CUSTOMFLIGHT.PLN"),
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft Flight Simulator 2024\MISSIONS\Custom\CustomFlight\CUSTOMFLIGHT.PLN"),
    ];

    /// <summary>True when the native SimConnect library is present next to the app.</summary>
    public static bool IsSimConnectAvailable() =>
        File.Exists(Path.Combine(AppContext.BaseDirectory, "SimConnect.dll"));

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_thread is not null)
        {
            return Task.CompletedTask;
        }

        if (!IsSimConnectAvailable())
        {
            LastError = "SimConnect.dll not found next to the application. Reinstall Flight Studio.";
            SetState(SimulatorConnectionState.Failed);
            return Task.CompletedTask;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        SetState(SimulatorConnectionState.Connecting);

        _thread = new Thread(() => SafeRun(_cts.Token))
        {
            IsBackground = true,
            Name = "SimConnect",
        };
        _thread.Start();
        return Task.CompletedTask;
    }

    /// <summary>
    /// Outer guard: any failure in the SimConnect loop (including assembly-load
    /// failures while JIT-compiling <see cref="RunLoop"/>) must surface as a
    /// Failed state with a message — never crash the whole application.
    /// </summary>
    private void SafeRun(CancellationToken token)
    {
        try
        {
            RunLoop(token);
        }
        catch (Exception ex)
        {
            LastError = $"SimConnect could not start: {ex.Message}";
            SetState(SimulatorConnectionState.Failed);
        }
    }

    public Task StopAsync()
    {
        var cts = _cts;
        if (cts is null)
        {
            return Task.CompletedTask;
        }

        _cts = null;
        cts.Cancel();
        _simEvent?.Set(); // wake the receive loop so it can exit promptly

        var thread = _thread;
        _thread = null;
        if (thread is not null && thread.IsAlive && Environment.CurrentManagedThreadId != thread.ManagedThreadId)
        {
            thread.Join(TimeSpan.FromSeconds(3));
        }

        cts.Dispose();
        SetState(SimulatorConnectionState.Disconnected);
        return Task.CompletedTask;
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    /// <summary>
    /// Switches the simulator camera (experimental, spec §12). Executed on the
    /// SimConnect thread; the sim pilot always keeps manual camera control.
    /// </summary>
    public bool TrySetCameraView(int view)
    {
        if (ConnectionState != SimulatorConnectionState.Connected
            || view < 1 || view > CameraStates.Length)
        {
            return false;
        }

        int state = CameraStates[view - 1];
        _pendingActions.Enqueue(sim =>
        {
            sim.SetDataOnSimObject(
                SimConnectDefinitions.Definitions.CameraState,
                SimConnect.SIMCONNECT_OBJECT_ID_USER,
                SIMCONNECT_DATA_SET_FLAG.DEFAULT,
                new CameraStateStruct { State = state });
            Log.Info("SimConnect", $"Camera view {view} requested (CAMERA STATE {state}).");
        });
        _simEvent?.Set();
        return true;
    }

    // ----- Dedicated SimConnect thread -----

    [MethodImpl(MethodImplOptions.NoInlining)]
    private void RunLoop(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            SimConnect? sim = null;
            using var simEvent = new EventWaitHandle(false, EventResetMode.AutoReset);
            _simEvent = simEvent;

            try
            {
                // Throws COMException if MSFS is not running — handled below.
                sim = new SimConnect(AppName, IntPtr.Zero, 0, simEvent, 0);

                bool quit = false;

                sim.OnRecvOpen += (_, data) =>
                {
                    LastError = null;
                    Log.Info("SimConnect", "Connected to MSFS.");
                    SetState(SimulatorConnectionState.Connected);
                };

                sim.OnRecvQuit += (_, _) =>
                {
                    Log.Info("SimConnect", "Simulator quit event received.");
                    quit = true;
                };

                sim.OnRecvException += (_, data) =>
                {
                    LastError = $"SimConnect exception: {(SIMCONNECT_EXCEPTION)data.dwException}";
                    Log.Warn("SimConnect", LastError);
                };

                sim.OnRecvSimobjectData += (_, data) =>
                {
                    if (data.dwRequestID == (uint)SimConnectDefinitions.Requests.Telemetry
                        && data.dwData is { Length: > 0 } && data.dwData[0] is SimTelemetryStruct t)
                    {
                        var snapshot = MapSnapshot(t, DateTimeOffset.UtcNow);
                        Latest = snapshot;
                        TelemetryReceived?.Invoke(this, snapshot);
                    }
                };

                // Flight plan: ask for the active plan now, and follow activation changes.
                sim.OnRecvSystemState += (s, data) =>
                {
                    if (data.dwRequestID == (uint)SimConnectDefinitions.Requests.FlightPlanState)
                    {
                        Log.Info("SimConnect", $"System state FlightPlan = \"{data.szString}\"");
                        if (!string.IsNullOrWhiteSpace(data.szString))
                        {
                            ApplyPlan(FlightPlanParser.ParseFile(data.szString), s, "system state");
                        }
                    }
                };

                sim.OnRecvEventFilename += (s, data) =>
                {
                    if (data.uEventID == (uint)SimConnectDefinitions.SystemEvents.FlightPlanActivated
                        && !string.IsNullOrWhiteSpace(data.szFileName))
                    {
                        Log.Info("SimConnect", $"FlightPlanActivated: \"{data.szFileName}\"");
                        ApplyPlan(FlightPlanParser.ParseFile(data.szFileName), s, "activation event");
                    }
                    else if (data.uEventID == (uint)SimConnectDefinitions.SystemEvents.FlightLoaded)
                    {
                        Log.Info("SimConnect", "FlightLoaded: resetting flight tracking.");
                        _liftoffUtc = null;
                        _wasOnGround = true;
                        _planFilePath = null;
                        s.RequestSystemState(SimConnectDefinitions.Requests.FlightPlanState, "FlightPlan");
                    }
                };

                sim.OnRecvEvent += (_, data) =>
                {
                    if (data.uEventID == (uint)SimConnectDefinitions.SystemEvents.FlightPlanDeactivated)
                    {
                        Log.Info("SimConnect", "Flight plan deactivated.");
                        _plan = null;
                        _planFilePath = null;
                    }
                };

                // Airport coordinates resolved by ICAO for distance/ETE/progress.
                sim.OnRecvFacilityData += (_, data) =>
                {
                    if (data.Data is { Length: > 0 } && data.Data[0] is AirportFacilityStruct apt)
                    {
                        var plan = _plan;
                        if (plan is null)
                        {
                            return;
                        }

                        if (data.UserRequestId == (uint)SimConnectDefinitions.Requests.DepartureAirport)
                        {
                            _plan = plan with { DepartureLat = apt.Latitude, DepartureLon = apt.Longitude };
                            Log.Info("SimConnect", $"Departure {plan.DepartureIcao} at {apt.Latitude:F3}, {apt.Longitude:F3}");
                        }
                        else if (data.UserRequestId == (uint)SimConnectDefinitions.Requests.DestinationAirport)
                        {
                            _plan = plan with { DestinationLat = apt.Latitude, DestinationLon = apt.Longitude };
                            Log.Info("SimConnect", $"Destination {plan.DestinationIcao} at {apt.Latitude:F3}, {apt.Longitude:F3}");
                        }
                    }
                };

                SimConnectDefinitions.RegisterTelemetryDefinition(sim);
                SimConnectDefinitions.RegisterAirportFacilityDefinition(sim);
                SimConnectDefinitions.RegisterCameraDefinition(sim);

                sim.SubscribeToSystemEvent(SimConnectDefinitions.SystemEvents.FlightPlanActivated, "FlightPlanActivated");
                sim.SubscribeToSystemEvent(SimConnectDefinitions.SystemEvents.FlightPlanDeactivated, "FlightPlanDeactivated");
                sim.SubscribeToSystemEvent(SimConnectDefinitions.SystemEvents.FlightLoaded, "FlightLoaded");
                sim.RequestSystemState(SimConnectDefinitions.Requests.FlightPlanState, "FlightPlan");

                // ~4 updates per second (every 15 sim frames at 60 fps).
                sim.RequestDataOnSimObject(
                    SimConnectDefinitions.Requests.Telemetry,
                    SimConnectDefinitions.Definitions.Telemetry,
                    SimConnect.SIMCONNECT_OBJECT_ID_USER,
                    SIMCONNECT_PERIOD.SIM_FRAME,
                    SIMCONNECT_DATA_REQUEST_FLAG.DEFAULT,
                    0, 15, 0);

                // Pump messages until cancelled or the simulator quits.
                var lastPlanProbe = DateTime.MinValue;
                while (!token.IsCancellationRequested && !quit)
                {
                    if (simEvent.WaitOne(1000))
                    {
                        sim.ReceiveMessage();
                    }

                    // Execute queued cross-thread actions (e.g. camera changes).
                    while (_pendingActions.TryDequeue(out var action))
                    {
                        try
                        {
                            action(sim);
                        }
                        catch (Exception ex)
                        {
                            Log.Warn("SimConnect", $"Queued action failed: {ex.Message}");
                        }
                    }

                    // The sim does not always announce World Map plans over SimConnect
                    // (verified MSFS 2024): fall back to its own plan file on disk.
                    if (DateTime.UtcNow - lastPlanProbe > TimeSpan.FromSeconds(10))
                    {
                        lastPlanProbe = DateTime.UtcNow;
                        CheckFallbackPlan(sim);
                    }
                }

                if (quit && !token.IsCancellationRequested)
                {
                    LastError = "MSFS 2024 was closed.";
                    SetState(SimulatorConnectionState.Reconnecting);
                }
            }
            catch (COMException)
            {
                // Simulator not running (or connection refused) — retry quietly.
                if (ConnectionState != SimulatorConnectionState.Reconnecting)
                {
                    LastError = "Waiting for MSFS 2024… start the simulator and load a flight.";
                    SetState(SimulatorConnectionState.Connecting);
                }
            }
            catch (Exception ex)
            {
                LastError = $"SimConnect error: {ex.Message}";
                SetState(SimulatorConnectionState.Reconnecting);
            }
            finally
            {
                _simEvent = null;
                sim?.Dispose();
            }

            if (!token.IsCancellationRequested)
            {
                token.WaitHandle.WaitOne(RetryInterval);
            }
        }
    }

    private void SetState(SimulatorConnectionState state)
    {
        if (ConnectionState == state)
        {
            return;
        }

        ConnectionState = state;
        ConnectionStateChanged?.Invoke(this, state);
    }

    /// <summary>Adopts a parsed plan and asks the sim for missing airport coordinates.</summary>
    private void ApplyPlan(ActiveFlightPlan? plan, SimConnect sim, string source)
    {
        if (plan is null)
        {
            return;
        }

        _plan = plan;
        Log.Info("SimConnect", $"Flight plan from {source}: {plan.DepartureIcao} -> {plan.DestinationIcao}");

        try
        {
            if (plan.DepartureLat is null && plan.DepartureIcao.Length > 0)
            {
                sim.RequestFacilityData(
                    SimConnectDefinitions.Definitions.AirportFacility,
                    SimConnectDefinitions.Requests.DepartureAirport,
                    plan.DepartureIcao, string.Empty);
            }

            if (plan.DestinationLat is null && plan.DestinationIcao.Length > 0)
            {
                sim.RequestFacilityData(
                    SimConnectDefinitions.Definitions.AirportFacility,
                    SimConnectDefinitions.Requests.DestinationAirport,
                    plan.DestinationIcao, string.Empty);
            }
        }
        catch (COMException ex)
        {
            Log.Warn("SimConnect", $"Facility request failed: {ex.Message}");
        }
    }

    /// <summary>Reads the sim's own CUSTOMFLIGHT.PLN when no plan was announced, and reloads on change.</summary>
    private void CheckFallbackPlan(SimConnect sim)
    {
        foreach (var path in FallbackPlanPaths)
        {
            if (!File.Exists(path))
            {
                continue;
            }

            var mtime = File.GetLastWriteTimeUtc(path);

            if (path == _planFilePath && mtime == _planFileTime)
            {
                return; // unchanged, already loaded
            }

            // Ignore plans from old sessions when we already have fresher data.
            if (_plan is not null && mtime < DateTime.UtcNow.AddHours(-12))
            {
                return;
            }

            var plan = FlightPlanParser.ParseFile(path);
            if (plan is not null)
            {
                _planFilePath = path;
                _planFileTime = mtime;
                ApplyPlan(plan, sim, $"plan file ({Path.GetFileName(path)})");
            }

            return;
        }
    }

    internal TelemetrySnapshot MapSnapshot(SimTelemetryStruct t, DateTimeOffset now)
    {
        bool onGround = t.SimOnGround != 0;

        // Track liftoff for elapsed flight time.
        if (_wasOnGround && !onGround)
        {
            _liftoffUtc = now;
        }

        _wasOnGround = onGround;

        // Route-derived values (Calculated, only when the sim provided a plan).
        var plan = _plan;
        double? distRemaining = null;
        double? progress = null;
        double? eteMinutes = null;

        if (plan?.DestinationLat is { } dstLat && plan.DestinationLon is { } dstLon)
        {
            distRemaining = Core.Geo.GeoMath.DistanceNm(t.LatitudeDegrees, t.LongitudeDegrees, dstLat, dstLon);

            if (plan.DirectDistanceNm is { } total && total > 5)
            {
                progress = Math.Clamp((1 - distRemaining.Value / total) * 100, 0, 100);
            }

            if (t.GroundSpeedKnots > 40)
            {
                eteMinutes = distRemaining.Value / t.GroundSpeedKnots * 60;
            }
        }

        return new TelemetrySnapshot
        {
            Timestamp = now,
            AircraftTitle = TelemetryValue<string>.Live(t.Title ?? string.Empty, now),
        AtcModel = TelemetryValue<string>.Live(t.AtcModel ?? string.Empty, now),
        TailNumber = TelemetryValue<string>.Live(t.AtcId ?? string.Empty, now),
        EngineCount = TelemetryValue<int>.Live((int)t.NumberOfEngines, now),
        IndicatedAirspeedKnots = TelemetryValue<double>.Live(t.AirspeedIndicatedKnots, now),
        TrueAirspeedKnots = TelemetryValue<double>.Live(t.AirspeedTrueKnots, now),
        GroundSpeedKnots = TelemetryValue<double>.Live(t.GroundSpeedKnots, now),
        IndicatedAltitudeFeet = TelemetryValue<double>.Live(t.IndicatedAltitudeFeet, now),
        HeightAboveGroundFeet = TelemetryValue<double>.Live(t.AltAboveGroundFeet, now),
        VerticalSpeedFpm = TelemetryValue<double>.Live(t.VerticalSpeedFpm, now),
        TrueHeadingDegrees = TelemetryValue<double>.Live(t.HeadingTrueDegrees, now),
        MagneticHeadingDegrees = TelemetryValue<double>.Live(t.HeadingMagneticDegrees, now),
        PitchDegrees = TelemetryValue<double>.Live(t.PitchDegrees, now),
        BankDegrees = TelemetryValue<double>.Live(t.BankDegrees, now),
        LatitudeDegrees = TelemetryValue<double>.Live(t.LatitudeDegrees, now),
        LongitudeDegrees = TelemetryValue<double>.Live(t.LongitudeDegrees, now),
        OnGround = TelemetryValue<bool>.Live(t.SimOnGround != 0, now),
        FuelTotalQuantityGallons = TelemetryValue<double>.Live(t.FuelTotalQuantityGallons, now),
        FuelPercent = t.FuelTotalCapacityGallons > 0
            ? TelemetryValue<double>.Calculated(
                Math.Round(t.FuelTotalQuantityGallons / t.FuelTotalCapacityGallons * 100, 1), now)
            : TelemetryValue<double>.Unsupported(),
        AnyEngineRunning = TelemetryValue<bool>.Live(t.Engine1Combustion != 0, now),
        GearDown = TelemetryValue<bool>.Live(t.GearHandlePosition != 0, now),
        FlapsPercent = TelemetryValue<double>.Live(t.FlapsHandlePercent, now),
        ParkingBrakeOn = TelemetryValue<bool>.Live(t.ParkingBrakePosition != 0, now),
        AutopilotOn = TelemetryValue<bool>.Live(t.AutopilotMaster != 0, now),
        WindDirectionDegrees = TelemetryValue<double>.Live(t.AmbientWindDirectionDegrees, now),
        WindSpeedKnots = TelemetryValue<double>.Live(t.AmbientWindVelocityKnots, now),
        OutsideAirTempCelsius = TelemetryValue<double>.Live(Math.Round(t.AmbientTemperatureCelsius, 1), now),
        SimLocalTimeSeconds = TelemetryValue<double>.Live(t.LocalTimeSeconds, now),
        SimZuluTimeSeconds = TelemetryValue<double>.Live(t.ZuluTimeSeconds, now),
        SeatbeltSignOn = TelemetryValue<bool>.Live(t.SeatbeltSignOn != 0, now),
        // Route data from the simulator's active flight plan (Live) and values
        // Flight Studio derives from it (Calculated). Honest Unsupported otherwise.
        DepartureIcao = !string.IsNullOrEmpty(plan?.DepartureIcao)
            ? TelemetryValue<string>.Live(plan.DepartureIcao, now)
            : TelemetryValue<string>.Unsupported(),
        DestinationIcao = !string.IsNullOrEmpty(plan?.DestinationIcao)
            ? TelemetryValue<string>.Live(plan.DestinationIcao, now)
            : TelemetryValue<string>.Unsupported(),
        DistanceRemainingNm = distRemaining is { } rem
            ? TelemetryValue<double>.Calculated(Math.Round(rem, 1), now)
            : TelemetryValue<double>.Unsupported(),
        FlightProgressPercent = progress is { } prog
            ? TelemetryValue<double>.Calculated(Math.Round(prog, 1), now)
            : TelemetryValue<double>.Unsupported(),
        EteMinutes = eteMinutes is { } ete
            ? TelemetryValue<double>.Calculated(Math.Round(ete, 1), now)
            : TelemetryValue<double>.Unsupported(),
        EtaUtc = eteMinutes is { } ete2
            ? TelemetryValue<DateTimeOffset>.Calculated(now.AddMinutes(ete2), now)
            : TelemetryValue<DateTimeOffset>.Unsupported(),
        ElapsedMinutes = _liftoffUtc is { } liftoff
            ? TelemetryValue<double>.Calculated(Math.Round((now - liftoff).TotalMinutes, 1), now)
            : TelemetryValue<double>.Unsupported(),
    };
    }
}

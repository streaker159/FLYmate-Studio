using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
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
    private const string AppName = "Flight Studio";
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
                    SetState(SimulatorConnectionState.Connected);
                };

                sim.OnRecvQuit += (_, _) => quit = true;

                sim.OnRecvException += (_, data) =>
                {
                    LastError = $"SimConnect exception: {(SIMCONNECT_EXCEPTION)data.dwException}";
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

                SimConnectDefinitions.RegisterTelemetryDefinition(sim);

                // ~4 updates per second (every 15 sim frames at 60 fps).
                sim.RequestDataOnSimObject(
                    SimConnectDefinitions.Requests.Telemetry,
                    SimConnectDefinitions.Definitions.Telemetry,
                    SimConnect.SIMCONNECT_OBJECT_ID_USER,
                    SIMCONNECT_PERIOD.SIM_FRAME,
                    SIMCONNECT_DATA_REQUEST_FLAG.DEFAULT,
                    0, 15, 0);

                // Pump messages until cancelled or the simulator quits.
                while (!token.IsCancellationRequested && !quit)
                {
                    if (simEvent.WaitOne(1000))
                    {
                        sim.ReceiveMessage();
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

    internal static TelemetrySnapshot MapSnapshot(SimTelemetryStruct t, DateTimeOffset now) => new()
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
        // Route/progress data (ETE, ETA, distance) requires a flight plan source —
        // arrives with flight-plan integration; honestly reported as Unsupported for now.
        DistanceRemainingNm = TelemetryValue<double>.Unsupported(),
        EteMinutes = TelemetryValue<double>.Unsupported(),
        EtaUtc = TelemetryValue<DateTimeOffset>.Unsupported(),
        ElapsedMinutes = TelemetryValue<double>.Unsupported(),
        FlightProgressPercent = TelemetryValue<double>.Unsupported(),
    };
}

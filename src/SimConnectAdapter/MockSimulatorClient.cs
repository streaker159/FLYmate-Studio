using FlightStudio.Core.Simulator;
using FlightStudio.Core.Telemetry;

namespace FlightStudio.SimConnectAdapter;

/// <summary>
/// Simulator-independent test mode (spec §3): generates a realistic, continuous
/// mock flight so every feature can be exercised without MSFS running.
/// The simulated flight loops: parked → taxi → takeoff → climb → cruise →
/// descent → approach → landing → taxi in → parked.
/// </summary>
public sealed class MockSimulatorClient : ISimulatorClient
{
    public string Name => "Mock flight data (simulator not required)";

    public SimulatorConnectionState ConnectionState { get; private set; } = SimulatorConnectionState.Disconnected;

    public TelemetrySnapshot? Latest { get; private set; }

    public event EventHandler<SimulatorConnectionState>? ConnectionStateChanged;
    public event EventHandler<TelemetrySnapshot>? TelemetryReceived;

    /// <summary>Telemetry update interval. User-configurable per spec §3.</summary>
    public TimeSpan UpdateInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private double _elapsedSeconds;

    // Total duration of one simulated flight cycle, in seconds.
    private const double CycleSeconds = 600;

    public Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (_loop is not null)
        {
            return Task.CompletedTask;
        }

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        SetState(SimulatorConnectionState.Connecting);
        SetState(SimulatorConnectionState.Connected);
        _loop = Task.Run(() => RunAsync(_cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        if (_cts is null)
        {
            return;
        }

        _cts.Cancel();
        try
        {
            if (_loop is not null)
            {
                await _loop.ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // expected on stop
        }

        _cts.Dispose();
        _cts = null;
        _loop = null;
        SetState(SimulatorConnectionState.Disconnected);
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    /// <summary>Mock camera change: logged only (no simulator attached).</summary>
    public bool TrySetCameraView(int view)
    {
        if (ConnectionState != SimulatorConnectionState.Connected || view is < 1 or > 5)
        {
            return false;
        }

        Core.Diagnostics.Log.Info("MockSim", $"Camera view {view} requested (mock, no-op).");
        return true;
    }

    private async Task RunAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            _elapsedSeconds = (_elapsedSeconds + UpdateInterval.TotalSeconds) % CycleSeconds;
            var snapshot = BuildSnapshot(_elapsedSeconds, DateTimeOffset.UtcNow);
            Latest = snapshot;
            TelemetryReceived?.Invoke(this, snapshot);
            await Task.Delay(UpdateInterval, token).ConfigureAwait(false);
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

    /// <summary>
    /// Piecewise flight profile keyed by elapsed seconds within the cycle.
    /// Exposed as internal static for unit testing.
    /// </summary>
    internal static TelemetrySnapshot BuildSnapshot(double t, DateTimeOffset now)
    {
        // Phase segment boundaries (seconds).
        // 0-40 parked | 40-90 taxi out | 90-110 takeoff roll | 110-170 initial climb
        // 170-260 climb | 260-380 cruise | 380-470 descent | 470-540 approach
        // 540-555 landing/rollout | 555-590 taxi in | 590-600 parked
        double gs, vs, agl, alt, ias, pitch;
        bool onGround, engines = true, parkingBrake = false, gearDown = true;

        if (t < 40)
        {
            (gs, vs, agl, ias, pitch) = (0, 0, 0, 0, 0);
            onGround = true; engines = t > 20; parkingBrake = t <= 25;
        }
        else if (t < 90)
        {
            (gs, vs, agl, ias, pitch) = (15, 0, 0, 15, 0);
            onGround = true;
        }
        else if (t < 110)
        {
            double k = (t - 90) / 20.0;
            (gs, vs, agl, ias, pitch) = (40 + k * 110, 0, 0, 40 + k * 100, k * 5);
            onGround = true;
        }
        else if (t < 170)
        {
            double k = (t - 110) / 60.0;
            (gs, vs, agl, ias, pitch) = (160 + k * 60, 2200, k * 2800, 150 + k * 50, 12);
            onGround = false; gearDown = k < 0.2;
        }
        else if (t < 260)
        {
            double k = (t - 170) / 90.0;
            (gs, vs, agl, ias, pitch) = (230 + k * 120, 1800, 2800 + k * 27200, 210 + k * 50, 8);
            onGround = false; gearDown = false;
        }
        else if (t < 380)
        {
            (gs, vs, agl, ias, pitch) = (450, 0, 30000, 270, 2);
            onGround = false; gearDown = false;
        }
        else if (t < 470)
        {
            double k = (t - 380) / 90.0;
            (gs, vs, agl, ias, pitch) = (450 - k * 170, -1800, 30000 - k * 26000, 270 - k * 80, -2);
            onGround = false; gearDown = false;
        }
        else if (t < 540)
        {
            double k = (t - 470) / 70.0;
            (gs, vs, agl, ias, pitch) = (280 - k * 140, -700, 4000 - k * 3950, 190 - k * 55, 1);
            onGround = false; gearDown = k > 0.3;
        }
        else if (t < 555)
        {
            double k = (t - 540) / 15.0;
            (gs, vs, agl, ias, pitch) = (135 - k * 110, 0, 0, 130 - k * 105, 0);
            onGround = true;
        }
        else if (t < 590)
        {
            (gs, vs, agl, ias, pitch) = (12, 0, 0, 12, 0);
            onGround = true;
        }
        else
        {
            (gs, vs, agl, ias, pitch) = (0, 0, 0, 0, 0);
            onGround = true; engines = false; parkingBrake = true;
        }

        alt = 430 + agl; // field elevation 430 ft

        double fuelPct = 92 - (t / CycleSeconds) * 20;

        // Flight progress: gate-to-gate KSEA → KPDX demo route (~129 nm).
        const double totalDistanceNm = 129;
        const double flightStart = 90, flightEnd = 555;
        double progress = t <= flightStart ? 0
            : t >= flightEnd ? 100
            : (t - flightStart) / (flightEnd - flightStart) * 100;
        double distRemaining = totalDistanceNm * (1 - progress / 100);
        double eteMinutes = t >= flightEnd ? 0 : (flightEnd - Math.Max(t, flightStart)) / 60.0;
        double elapsedMinutes = t <= 40 ? 0 : (t - 40) / 60.0;

        return new TelemetrySnapshot
        {
            Timestamp = now,
            AircraftTitle = TelemetryValue<string>.Live("Flight Studio Demo A320", now),
            AtcModel = TelemetryValue<string>.Live("A320", now),
            TailNumber = TelemetryValue<string>.Live("FS-DEMO", now),
            EngineCount = TelemetryValue<int>.Live(2, now),
            IndicatedAirspeedKnots = TelemetryValue<double>.Live(Round1(ias), now),
            TrueAirspeedKnots = TelemetryValue<double>.Live(Round1(ias * (1 + agl / 60000.0)), now),
            GroundSpeedKnots = TelemetryValue<double>.Live(Round1(gs), now),
            IndicatedAltitudeFeet = TelemetryValue<double>.Live(Math.Round(alt), now),
            HeightAboveGroundFeet = TelemetryValue<double>.Live(Math.Round(agl), now),
            VerticalSpeedFpm = TelemetryValue<double>.Live(Math.Round(vs), now),
            TrueHeadingDegrees = TelemetryValue<double>.Live(Round1((85 + t * 0.2) % 360), now),
            MagneticHeadingDegrees = TelemetryValue<double>.Live(Round1((83 + t * 0.2) % 360), now),
            PitchDegrees = TelemetryValue<double>.Live(Round1(pitch), now),
            BankDegrees = TelemetryValue<double>.Live(0, now),
            LatitudeDegrees = TelemetryValue<double>.Live(Round1(47.43 + t * 0.0005), now),
            LongitudeDegrees = TelemetryValue<double>.Live(Round1(-122.30 + t * 0.001), now),
            OnGround = TelemetryValue<bool>.Live(onGround, now),
            FuelTotalQuantityGallons = TelemetryValue<double>.Live(Round1(fuelPct * 60), now),
            FuelPercent = TelemetryValue<double>.Live(Round1(fuelPct), now),
            AnyEngineRunning = TelemetryValue<bool>.Live(engines, now),
            GearDown = TelemetryValue<bool>.Live(gearDown, now),
            FlapsPercent = TelemetryValue<double>.Live(onGround && gs > 30 ? 25 : 0, now),
            ParkingBrakeOn = TelemetryValue<bool>.Live(parkingBrake, now),
            AutopilotOn = TelemetryValue<bool>.Live(!onGround && agl > 1000, now),
            SeatbeltSignOn = TelemetryValue<bool>.Live(t is > 25 and < 170 or > 470 and < 590, now),
            WindDirectionDegrees = TelemetryValue<double>.Live(240, now),
            WindSpeedKnots = TelemetryValue<double>.Live(8, now),
            OutsideAirTempCelsius = TelemetryValue<double>.Live(Round1(15 - agl * 0.00198), now),
            // Demo clock: UTC from real time, local = UTC+10 (Brisbane-style demo).
            SimZuluTimeSeconds = TelemetryValue<double>.Live(now.TimeOfDay.TotalSeconds, now),
            SimLocalTimeSeconds = TelemetryValue<double>.Live((now.TimeOfDay.TotalSeconds + 10 * 3600) % 86400, now),
            DistanceRemainingNm = TelemetryValue<double>.Calculated(Round1(distRemaining), now),
            EteMinutes = TelemetryValue<double>.Calculated(Round1(eteMinutes), now),
            EtaUtc = TelemetryValue<DateTimeOffset>.Calculated(now.AddMinutes(eteMinutes), now),
            ElapsedMinutes = TelemetryValue<double>.Calculated(Round1(elapsedMinutes), now),
            FlightProgressPercent = TelemetryValue<double>.Calculated(Round1(progress), now),
            FlightNumber = TelemetryValue<string>.Manual("FS001", now),
            AirlineName = TelemetryValue<string>.Manual("Flight Studio Air", now),
            DepartureIcao = TelemetryValue<string>.Manual("KSEA", now),
            DestinationIcao = TelemetryValue<string>.Manual("KPDX", now),
        };
    }

    private static double Round1(double v) => Math.Round(v, 1);
}

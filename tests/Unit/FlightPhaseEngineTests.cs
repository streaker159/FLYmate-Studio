using FlightStudio.Core.FlightPhases;
using FlightStudio.Core.Telemetry;
using Xunit;

namespace FlightStudio.Tests.Unit;

public class FlightPhaseEngineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static TelemetrySnapshot Snapshot(
        DateTimeOffset at,
        bool onGround,
        double groundSpeed = 0,
        double verticalSpeed = 0,
        double agl = 0,
        bool engineRunning = true,
        bool parkingBrake = false,
        bool gearDown = true) => new()
    {
        Timestamp = at,
        OnGround = TelemetryValue<bool>.Live(onGround, at),
        GroundSpeedKnots = TelemetryValue<double>.Live(groundSpeed, at),
        VerticalSpeedFpm = TelemetryValue<double>.Live(verticalSpeed, at),
        HeightAboveGroundFeet = TelemetryValue<double>.Live(agl, at),
        AnyEngineRunning = TelemetryValue<bool>.Live(engineRunning, at),
        ParkingBrakeOn = TelemetryValue<bool>.Live(parkingBrake, at),
        GearDown = TelemetryValue<bool>.Live(gearDown, at),
    };

    private static FlightPhase Feed(FlightPhaseEngine engine, TelemetrySnapshot template, int seconds)
    {
        // Feed the same conditions once per second for the given duration.
        FlightPhase phase = engine.CurrentPhase;
        for (int i = 0; i <= seconds; i++)
        {
            var at = template.Timestamp.AddSeconds(i);
            phase = engine.Update(template with { Timestamp = at });
        }

        return phase;
    }

    [Fact]
    public void StartsUnknown()
    {
        var engine = new FlightPhaseEngine();
        Assert.Equal(FlightPhase.Unknown, engine.CurrentPhase);
    }

    [Fact]
    public void ParkedWhenStoppedWithBrakeSet()
    {
        var engine = new FlightPhaseEngine();
        var phase = Feed(engine, Snapshot(T0, onGround: true, parkingBrake: true, engineRunning: false), 10);
        Assert.Equal(FlightPhase.Parked, phase);
    }

    [Fact]
    public void TakeoffRollWhenFastOnGround()
    {
        var engine = new FlightPhaseEngine();
        Feed(engine, Snapshot(T0, onGround: true, groundSpeed: 15), 10);
        var phase = Feed(engine, Snapshot(T0.AddSeconds(20), onGround: true, groundSpeed: 90), 10);
        Assert.Equal(FlightPhase.TakeoffRoll, phase);
    }

    [Fact]
    public void ClimbWhenAirborneAscending()
    {
        var engine = new FlightPhaseEngine();
        var phase = Feed(engine, Snapshot(T0, onGround: false, groundSpeed: 250, verticalSpeed: 2000, agl: 5000), 10);
        Assert.Equal(FlightPhase.Climb, phase);
    }

    [Fact]
    public void CruiseWhenLevelAtAltitude()
    {
        var engine = new FlightPhaseEngine();
        var phase = Feed(engine, Snapshot(T0, onGround: false, groundSpeed: 450, verticalSpeed: 50, agl: 30000), 10);
        Assert.Equal(FlightPhase.Cruise, phase);
    }

    [Fact]
    public void DescentWhenDescendingFromAltitude()
    {
        var engine = new FlightPhaseEngine();
        var phase = Feed(engine, Snapshot(T0, onGround: false, groundSpeed: 400, verticalSpeed: -1800, agl: 25000), 10);
        Assert.Equal(FlightPhase.Descent, phase);
    }

    [Fact]
    public void FinalApproachWhenLowGearDownDescending()
    {
        var engine = new FlightPhaseEngine();
        var phase = Feed(engine, Snapshot(T0, onGround: false, groundSpeed: 140, verticalSpeed: -700, agl: 800, gearDown: true), 10);
        Assert.Equal(FlightPhase.FinalApproach, phase);
    }

    [Fact]
    public void HysteresisRejectsBriefSpikes()
    {
        var engine = new FlightPhaseEngine { HoldTime = TimeSpan.FromSeconds(3) };
        Feed(engine, Snapshot(T0, onGround: false, groundSpeed: 450, verticalSpeed: 0, agl: 30000), 10);
        Assert.Equal(FlightPhase.Cruise, engine.CurrentPhase);

        // One single noisy descent frame must NOT change the accepted phase.
        engine.Update(Snapshot(T0.AddSeconds(11), onGround: false, groundSpeed: 450, verticalSpeed: -2000, agl: 29000));
        Assert.Equal(FlightPhase.Cruise, engine.CurrentPhase);
    }

    [Fact]
    public void ManualOverrideWins()
    {
        var engine = new FlightPhaseEngine();
        Feed(engine, Snapshot(T0, onGround: false, groundSpeed: 450, agl: 30000), 10);
        engine.SetManualOverride(FlightPhase.Descent);

        var phase = engine.Update(Snapshot(T0.AddSeconds(20), onGround: false, groundSpeed: 450, agl: 30000));
        Assert.Equal(FlightPhase.Descent, phase);

        engine.ClearManualOverride();
    }

    [Fact]
    public void UnknownWhenGroundStateUnavailable()
    {
        var engine = new FlightPhaseEngine();
        var snapshot = new TelemetrySnapshot { Timestamp = T0 };
        Assert.Equal(FlightPhase.Unknown, engine.Update(snapshot));
    }

    [Fact]
    public void PhaseChangedEventFires()
    {
        var engine = new FlightPhaseEngine();
        FlightPhaseChangedEventArgs? captured = null;
        engine.PhaseChanged += (_, e) => captured = e;

        Feed(engine, Snapshot(T0, onGround: true, parkingBrake: true, engineRunning: false), 10);

        Assert.NotNull(captured);
        Assert.Equal(FlightPhase.Unknown, captured.Previous);
        Assert.Equal(FlightPhase.Parked, captured.Current);
    }
}

using FlightStudio.Core.Telemetry;

namespace FlightStudio.Core.FlightPhases;

/// <summary>
/// Detects the current flight phase from telemetry with hysteresis so the phase
/// does not flap between states on noisy data (spec §5).
/// A candidate phase must persist for <see cref="HoldTime"/> before it is accepted.
/// Manual override always wins until cleared.
/// </summary>
public sealed class FlightPhaseEngine
{
    /// <summary>How long a candidate phase must persist before being accepted.</summary>
    public TimeSpan HoldTime { get; set; } = TimeSpan.FromSeconds(3);

    public FlightPhase CurrentPhase { get; private set; } = FlightPhase.Unknown;

    public FlightPhase? ManualOverride { get; private set; }

    /// <summary>Raised when the accepted phase changes. Carries (previous, current).</summary>
    public event EventHandler<FlightPhaseChangedEventArgs>? PhaseChanged;

    private FlightPhase _candidate = FlightPhase.Unknown;
    private DateTimeOffset _candidateSince = DateTimeOffset.MinValue;

    public void SetManualOverride(FlightPhase phase)
    {
        ManualOverride = phase;
        Accept(phase, DateTimeOffset.UtcNow);
    }

    public void ClearManualOverride() => ManualOverride = null;

    /// <summary>Feed a telemetry snapshot; returns the accepted phase.</summary>
    public FlightPhase Update(TelemetrySnapshot snapshot)
    {
        if (ManualOverride is { } overridden)
        {
            return overridden;
        }

        var detected = Classify(snapshot);
        var now = snapshot.Timestamp;

        if (detected == CurrentPhase)
        {
            _candidate = detected;
            return CurrentPhase;
        }

        if (detected != _candidate)
        {
            _candidate = detected;
            _candidateSince = now;
            return CurrentPhase;
        }

        if (now - _candidateSince >= HoldTime)
        {
            Accept(detected, now);
        }

        return CurrentPhase;
    }

    private void Accept(FlightPhase phase, DateTimeOffset at)
    {
        if (phase == CurrentPhase)
        {
            return;
        }

        var previous = CurrentPhase;
        CurrentPhase = phase;
        _candidate = phase;
        _candidateSince = at;
        PhaseChanged?.Invoke(this, new FlightPhaseChangedEventArgs(previous, phase, at));
    }

    private FlightPhase Classify(TelemetrySnapshot s)
    {
        // Without ground/speed data we cannot classify anything.
        if (!s.OnGround.HasValue)
        {
            return FlightPhase.Unknown;
        }

        bool onGround = s.OnGround.Value;
        double gs = s.GroundSpeedKnots.HasValue ? s.GroundSpeedKnots.Value : 0;
        double vs = s.VerticalSpeedFpm.HasValue ? s.VerticalSpeedFpm.Value : 0;
        double agl = s.HeightAboveGroundFeet.HasValue ? s.HeightAboveGroundFeet.Value : 0;
        bool engineRunning = s.AnyEngineRunning.HasValue && s.AnyEngineRunning.Value;
        bool parkingBrake = s.ParkingBrakeOn.HasValue && s.ParkingBrakeOn.Value;
        bool gearDown = !s.GearDown.HasValue || s.GearDown.Value;

        if (onGround)
        {
            if (gs < 2)
            {
                return engineRunning && !parkingBrake ? FlightPhase.TaxiOut : FlightPhase.Parked;
            }

            if (gs < 35)
            {
                // Slow ground movement: taxi. Direction (out vs in) depends on prior phase.
                return CameFromAirborne() ? FlightPhase.TaxiIn : FlightPhase.TaxiOut;
            }

            // Fast on the runway: accelerating = takeoff roll, decelerating = rollout.
            return CameFromAirborne() ? FlightPhase.Rollout : FlightPhase.TakeoffRoll;
        }

        // Airborne.
        if (agl < 1500)
        {
            if (vs > 300)
            {
                return FlightPhase.InitialClimb;
            }

            if (vs < -300)
            {
                return gearDown && agl < 1000 ? FlightPhase.FinalApproach : FlightPhase.Approach;
            }

            return agl < 100 ? FlightPhase.Landing : FlightPhase.Approach;
        }

        if (vs > 500)
        {
            return FlightPhase.Climb;
        }

        if (vs < -500)
        {
            return agl < 8000 ? FlightPhase.Approach : FlightPhase.Descent;
        }

        return FlightPhase.Cruise;
    }

    private bool CameFromAirborne() => CurrentPhase is FlightPhase.Landing
        or FlightPhase.Rollout
        or FlightPhase.FinalApproach
        or FlightPhase.Approach
        or FlightPhase.TaxiIn;
}

public sealed class FlightPhaseChangedEventArgs(FlightPhase previous, FlightPhase current, DateTimeOffset at)
    : EventArgs
{
    public FlightPhase Previous { get; } = previous;
    public FlightPhase Current { get; } = current;
    public DateTimeOffset At { get; } = at;
}

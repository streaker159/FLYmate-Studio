namespace FlightStudio.Core.FlightPhases;

/// <summary>Recognised flight phases, per spec §5.</summary>
public enum FlightPhase
{
    Unknown,
    Parked,
    TaxiOut,
    TakeoffRoll,
    InitialClimb,
    Climb,
    Cruise,
    Descent,
    Approach,
    FinalApproach,
    Landing,
    Rollout,
    TaxiIn,
    Shutdown,
}

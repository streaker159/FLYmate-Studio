namespace FlightStudio.Core.Telemetry;

/// <summary>
/// Classifies where a telemetry value came from, per spec §4:
/// no invented data may be displayed as though received from MSFS.
/// </summary>
public enum FieldAvailability
{
    /// <summary>Received live from the simulator.</summary>
    Live,

    /// <summary>Derived by Flight Studio from other live values.</summary>
    Calculated,

    /// <summary>Entered manually by the creator.</summary>
    Manual,

    /// <summary>The simulator/aircraft does not expose this value.</summary>
    Unsupported,

    /// <summary>No simulator connection; value is unknown or stale.</summary>
    Disconnected,
}

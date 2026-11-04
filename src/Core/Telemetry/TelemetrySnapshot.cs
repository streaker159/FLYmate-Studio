namespace FlightStudio.Core.Telemetry;

/// <summary>
/// An immutable, timestamped snapshot of normalised flight telemetry.
/// All consumers (dashboard, overlays, phase engine) read from this type only —
/// they never talk to SimConnect directly.
/// </summary>
public sealed record TelemetrySnapshot
{
    public required DateTimeOffset Timestamp { get; init; }

    // ----- Aircraft identification -----
    public TelemetryValue<string> AircraftTitle { get; init; } = TelemetryValue<string>.Disconnected();
    public TelemetryValue<string> AtcModel { get; init; } = TelemetryValue<string>.Disconnected();
    public TelemetryValue<string> TailNumber { get; init; } = TelemetryValue<string>.Disconnected();
    public TelemetryValue<int> EngineCount { get; init; } = TelemetryValue<int>.Disconnected();

    // ----- Movement -----
    public TelemetryValue<double> IndicatedAirspeedKnots { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> TrueAirspeedKnots { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> GroundSpeedKnots { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> IndicatedAltitudeFeet { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> HeightAboveGroundFeet { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> VerticalSpeedFpm { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> TrueHeadingDegrees { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> MagneticHeadingDegrees { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> PitchDegrees { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> BankDegrees { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> LatitudeDegrees { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> LongitudeDegrees { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<bool> OnGround { get; init; } = TelemetryValue<bool>.Disconnected();

    // ----- Systems -----
    public TelemetryValue<double> FuelTotalQuantityGallons { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> FuelPercent { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<bool> AnyEngineRunning { get; init; } = TelemetryValue<bool>.Disconnected();
    public TelemetryValue<bool> GearDown { get; init; } = TelemetryValue<bool>.Disconnected();
    public TelemetryValue<double> FlapsPercent { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<bool> ParkingBrakeOn { get; init; } = TelemetryValue<bool>.Disconnected();
    public TelemetryValue<bool> AutopilotOn { get; init; } = TelemetryValue<bool>.Disconnected();
    public TelemetryValue<bool> SeatbeltSignOn { get; init; } = TelemetryValue<bool>.Disconnected();

    // ----- Environment -----
    public TelemetryValue<double> WindDirectionDegrees { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> WindSpeedKnots { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> OutsideAirTempCelsius { get; init; } = TelemetryValue<double>.Disconnected();

    /// <summary>Simulator local time as seconds since midnight.</summary>
    public TelemetryValue<double> SimLocalTimeSeconds { get; init; } = TelemetryValue<double>.Disconnected();

    /// <summary>Simulator UTC (zulu) time as seconds since midnight.</summary>
    public TelemetryValue<double> SimZuluTimeSeconds { get; init; } = TelemetryValue<double>.Disconnected();

    // ----- Flight progress (Calculated from route/telemetry when possible) -----
    public TelemetryValue<double> DistanceRemainingNm { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> EteMinutes { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<DateTimeOffset> EtaUtc { get; init; } = TelemetryValue<DateTimeOffset>.Disconnected();
    public TelemetryValue<double> ElapsedMinutes { get; init; } = TelemetryValue<double>.Disconnected();
    public TelemetryValue<double> FlightProgressPercent { get; init; } = TelemetryValue<double>.Disconnected();

    // ----- Creator-entered (Manual) flight info -----
    public TelemetryValue<string> FlightNumber { get; init; } = TelemetryValue<string>.Unsupported();
    public TelemetryValue<string> AirlineName { get; init; } = TelemetryValue<string>.Unsupported();
    public TelemetryValue<string> DepartureIcao { get; init; } = TelemetryValue<string>.Unsupported();
    public TelemetryValue<string> DestinationIcao { get; init; } = TelemetryValue<string>.Unsupported();

    /// <summary>A snapshot representing a fully disconnected simulator.</summary>
    public static TelemetrySnapshot Disconnected(DateTimeOffset timestamp) => new()
    {
        Timestamp = timestamp,
    };
}

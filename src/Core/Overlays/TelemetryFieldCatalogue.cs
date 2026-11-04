namespace FlightStudio.Core.Overlays;

/// <summary>
/// Definition of a field a creator can place on an overlay.
/// Keys match the telemetry payload the overlay server sends.
/// </summary>
public sealed record TelemetryFieldDefinition(
    string Key,
    string Label,
    string Unit,
    int Decimals,
    bool IsText);

/// <summary>
/// Central catalogue of fields available in Overlay Studio (spec §4/§6).
/// </summary>
public static class TelemetryFieldCatalogue
{
    public static readonly IReadOnlyList<TelemetryFieldDefinition> All =
    [
        // Identification / flight info
        new("airlineName", "Airline", "", 0, true),
        new("flightNumber", "Flight number", "", 0, true),
        new("aircraftTitle", "Aircraft", "", 0, true),
        new("tailNumber", "Registration", "", 0, true),
        new("route", "Route (DEP ➔ DEST)", "", 0, true),
        new("departureIcao", "Departure", "", 0, true),
        new("destinationIcao", "Destination", "", 0, true),
        new("flightPhase", "Flight phase", "", 0, true),

        // Flight progress
        new("flightProgressBar", "Flight progress bar", "", 0, true),
        new("flightProgressPercent", "Flight progress", "%", 0, false),
        new("distanceRemainingNm", "Distance remaining", "nm", 0, false),
        new("ete", "Time remaining (ETE)", "", 0, true),
        new("eta", "Arrival (UTC)", "", 0, true),
        new("etaLocal", "Arrival (local)", "", 0, true),
        new("elapsedTime", "Elapsed flight time", "", 0, true),

        // Time
        new("localTime", "Local time", "", 0, true),
        new("utcTime", "UTC time", "", 0, true),

        // Movement
        new("indicatedAltitudeFeet", "Altitude", "ft", 0, false),
        new("heightAboveGroundFeet", "Height AGL", "ft", 0, false),
        new("verticalSpeedFpm", "V/S", "fpm", 0, false),
        new("indicatedAirspeedKnots", "Speed (IAS)", "kt", 0, false),
        new("trueAirspeedKnots", "True airspeed", "kt", 0, false),
        new("groundSpeedKnots", "Ground speed", "kt", 0, false),
        new("magneticHeadingDegrees", "Heading", "°", 0, false),

        // Systems
        new("fuelPercent", "Fuel", "%", 1, false),
        new("onGround", "On ground", "", 0, false),
        new("gearDown", "Gear down", "", 0, false),
        new("autopilotOn", "Autopilot", "", 0, false),
        new("seatbeltSignOn", "Seatbelt sign", "", 0, false),

        // Environment
        new("windDirectionDegrees", "Wind direction", "°", 0, false),
        new("windSpeedKnots", "Wind speed", "kt", 0, false),
        new("outsideAirTempCelsius", "OAT", "°C", 1, false),
    ];

    public static TelemetryFieldDefinition? Find(string key) =>
        All.FirstOrDefault(d => d.Key == key);
}

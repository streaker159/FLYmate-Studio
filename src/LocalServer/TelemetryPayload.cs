using System.Text.Json;
using System.Text.Json.Serialization;
using FlightStudio.Core.FlightPhases;
using FlightStudio.Core.Telemetry;

namespace FlightStudio.LocalServer;

internal static class TelemetryJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };
}

/// <summary>
/// Flat JSON payload sent to overlay browser clients. Every field carries its
/// availability so overlays can label Manual/Calculated/Disconnected data honestly.
/// </summary>
public sealed record TelemetryPayload
{
    public required DateTimeOffset Timestamp { get; init; }
    public required string Source { get; init; }
    public required string FlightPhase { get; init; }
    public required Dictionary<string, FieldPayload> Fields { get; init; }

    public static TelemetryPayload From(TelemetrySnapshot s, FlightPhase phase, string sourceName)
    {
        var fields = new Dictionary<string, FieldPayload>
        {
            ["aircraftTitle"] = FieldPayload.From(s.AircraftTitle),
            ["tailNumber"] = FieldPayload.From(s.TailNumber),
            ["indicatedAirspeedKnots"] = FieldPayload.From(s.IndicatedAirspeedKnots),
            ["trueAirspeedKnots"] = FieldPayload.From(s.TrueAirspeedKnots),
            ["groundSpeedKnots"] = FieldPayload.From(s.GroundSpeedKnots),
            ["indicatedAltitudeFeet"] = FieldPayload.From(s.IndicatedAltitudeFeet),
            ["heightAboveGroundFeet"] = FieldPayload.From(s.HeightAboveGroundFeet),
            ["verticalSpeedFpm"] = FieldPayload.From(s.VerticalSpeedFpm),
            ["magneticHeadingDegrees"] = FieldPayload.From(s.MagneticHeadingDegrees),
            ["onGround"] = FieldPayload.From(s.OnGround),
            ["fuelPercent"] = FieldPayload.From(s.FuelPercent),
            ["gearDown"] = FieldPayload.From(s.GearDown),
            ["autopilotOn"] = FieldPayload.From(s.AutopilotOn),
            ["windDirectionDegrees"] = FieldPayload.From(s.WindDirectionDegrees),
            ["windSpeedKnots"] = FieldPayload.From(s.WindSpeedKnots),
            ["outsideAirTempCelsius"] = FieldPayload.From(s.OutsideAirTempCelsius),
            ["flightNumber"] = FieldPayload.From(s.FlightNumber),
            ["airlineName"] = FieldPayload.From(s.AirlineName),
            ["departureIcao"] = FieldPayload.From(s.DepartureIcao),
            ["destinationIcao"] = FieldPayload.From(s.DestinationIcao),
        };

        return new TelemetryPayload
        {
            Timestamp = s.Timestamp,
            Source = sourceName,
            FlightPhase = phase.ToString(),
            Fields = fields,
        };
    }
}

public sealed record FieldPayload
{
    public object? Value { get; init; }
    public required string Availability { get; init; }

    public static FieldPayload From<T>(TelemetryValue<T> v) => new()
    {
        Value = v.HasValue ? v.Value : null,
        Availability = v.Availability.ToString(),
    };
}

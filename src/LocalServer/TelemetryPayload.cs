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
    public string Type { get; init; } = "telemetry";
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
            ["seatbeltSignOn"] = FieldPayload.From(s.SeatbeltSignOn),
            ["windDirectionDegrees"] = FieldPayload.From(s.WindDirectionDegrees),
            ["windSpeedKnots"] = FieldPayload.From(s.WindSpeedKnots),
            ["outsideAirTempCelsius"] = FieldPayload.From(s.OutsideAirTempCelsius),
            ["localTime"] = FieldPayload.From(ToClockText(s.SimLocalTimeSeconds, string.Empty)),
            ["utcTime"] = FieldPayload.From(ToClockText(s.SimZuluTimeSeconds, "Z")),
            ["distanceRemainingNm"] = FieldPayload.From(s.DistanceRemainingNm),
            ["flightProgressPercent"] = FieldPayload.From(s.FlightProgressPercent),
            ["ete"] = FieldPayload.From(ToDurationText(s.EteMinutes)),
            ["eta"] = FieldPayload.From(ToTimeText(s.EtaUtc)),
            ["etaLocal"] = FieldPayload.From(ToLocalEtaText(s)),
            ["elapsedTime"] = FieldPayload.From(ToDurationText(s.ElapsedMinutes)),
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

    /// <summary>Formats minutes as "7m" or "1h 23m" while preserving availability.</summary>
    internal static TelemetryValue<string> ToDurationText(TelemetryValue<double> v)
    {
        if (!v.HasValue)
        {
            return new TelemetryValue<string>(null, v.Availability, v.Timestamp);
        }

        int total = (int)Math.Round(v.Value);
        string text = total < 60 ? $"{total}m" : $"{total / 60}h {total % 60:00}m";
        return new TelemetryValue<string>(text, v.Availability, v.Timestamp);
    }

    /// <summary>Formats a UTC time as "HH:mmZ" while preserving availability.</summary>
    internal static TelemetryValue<string> ToTimeText(TelemetryValue<DateTimeOffset> v)
    {
        return v.HasValue
            ? new TelemetryValue<string>($"{v.Value:HH:mm}Z", v.Availability, v.Timestamp)
            : new TelemetryValue<string>(null, v.Availability, v.Timestamp);
    }

    /// <summary>Formats seconds-since-midnight as "HH:mm" (+ optional suffix).</summary>
    internal static TelemetryValue<string> ToClockText(TelemetryValue<double> secondsOfDay, string suffix)
    {
        if (!secondsOfDay.HasValue)
        {
            return new TelemetryValue<string>(null, secondsOfDay.Availability, secondsOfDay.Timestamp);
        }

        var t = TimeSpan.FromSeconds(((secondsOfDay.Value % 86400) + 86400) % 86400);
        return new TelemetryValue<string>(
            $"{t.Hours:00}:{t.Minutes:00}{suffix}", secondsOfDay.Availability, secondsOfDay.Timestamp);
    }

    /// <summary>
    /// Arrival time converted to the simulator's local timezone, derived from the
    /// difference between sim local and zulu clocks (Calculated).
    /// </summary>
    internal static TelemetryValue<string> ToLocalEtaText(TelemetrySnapshot s)
    {
        if (!s.EtaUtc.HasValue || !s.SimLocalTimeSeconds.HasValue || !s.SimZuluTimeSeconds.HasValue)
        {
            return TelemetryValue<string>.Unsupported();
        }

        double offset = s.SimLocalTimeSeconds.Value - s.SimZuluTimeSeconds.Value;

        // Normalize the midnight wrap into the valid timezone range (-12 h … +14 h).
        while (offset > 14 * 3600)
        {
            offset -= 86400;
        }

        while (offset < -12 * 3600)
        {
            offset += 86400;
        }

        var local = s.EtaUtc.Value.AddSeconds(offset);
        return new TelemetryValue<string>(
            $"{local:HH:mm}", FieldAvailability.Calculated, s.EtaUtc.Timestamp);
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

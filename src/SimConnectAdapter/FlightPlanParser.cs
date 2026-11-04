using System.Text.RegularExpressions;
using System.Xml.Linq;
using FlightStudio.Core.Geo;

namespace FlightStudio.SimConnectAdapter;

/// <summary>The route information read from the simulator's active flight plan.</summary>
public sealed record ActiveFlightPlan(
    string DepartureIcao,
    string DestinationIcao,
    double? DepartureLat,
    double? DepartureLon,
    double? DestinationLat,
    double? DestinationLon)
{
    /// <summary>Direct great-circle distance departure → destination, when both positions are known.</summary>
    public double? DirectDistanceNm =>
        DepartureLat is { } dla && DepartureLon is { } dlo
        && DestinationLat is { } ala && DestinationLon is { } alo
            ? GeoMath.DistanceNm(dla, dlo, ala, alo)
            : null;
}

/// <summary>
/// Parses MSFS flight plan (.PLN) files to obtain departure/destination.
/// Only reads documented plan XML — no invented route data (spec §16).
/// </summary>
public static class FlightPlanParser
{
    // e.g. N47° 26' 56.00",W122° 18' 30.00",+000433.00
    private static readonly Regex LlaRegex = new(
        @"([NS])\s*(\d+)[°\s]+(\d+)'\s*([\d.]+)""?\s*,\s*([EW])\s*(\d+)[°\s]+(\d+)'\s*([\d.]+)""?",
        RegexOptions.Compiled);

    public static ActiveFlightPlan? ParseFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                // The sim sometimes reports the path without an extension.
                if (File.Exists(path + ".PLN"))
                {
                    path += ".PLN";
                }
                else
                {
                    return null;
                }
            }

            return Parse(File.ReadAllText(path));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static ActiveFlightPlan? Parse(string plnXml)
    {
        try
        {
            var doc = XDocument.Parse(plnXml);

            string? departure = doc.Descendants("DepartureID").FirstOrDefault()?.Value?.Trim();
            string? destination = doc.Descendants("DestinationID").FirstOrDefault()?.Value?.Trim();

            if (string.IsNullOrEmpty(departure) && string.IsNullOrEmpty(destination))
            {
                return null;
            }

            var depLla = ParseLla(doc.Descendants("DepartureLLA").FirstOrDefault()?.Value);
            var dstLla = ParseLla(doc.Descendants("DestinationLLA").FirstOrDefault()?.Value);

            return new ActiveFlightPlan(
                departure ?? string.Empty,
                destination ?? string.Empty,
                depLla?.Lat, depLla?.Lon,
                dstLla?.Lat, dstLla?.Lon);
        }
        catch (Exception)
        {
            return null;
        }
    }

    internal static (double Lat, double Lon)? ParseLla(string? lla)
    {
        if (string.IsNullOrWhiteSpace(lla))
        {
            return null;
        }

        var m = LlaRegex.Match(lla);
        if (!m.Success)
        {
            return null;
        }

        double lat = double.Parse(m.Groups[2].Value) + double.Parse(m.Groups[3].Value) / 60.0
                   + double.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture) / 3600.0;
        if (m.Groups[1].Value == "S")
        {
            lat = -lat;
        }

        double lon = double.Parse(m.Groups[6].Value) + double.Parse(m.Groups[7].Value) / 60.0
                   + double.Parse(m.Groups[8].Value, System.Globalization.CultureInfo.InvariantCulture) / 3600.0;
        if (m.Groups[5].Value == "W")
        {
            lon = -lon;
        }

        return (lat, lon);
    }
}

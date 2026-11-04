namespace FlightStudio.Core.Geo;

/// <summary>Great-circle helpers used for distance/progress calculations.</summary>
public static class GeoMath
{
    private const double EarthRadiusNm = 3440.065;

    /// <summary>Great-circle distance between two coordinates in nautical miles.</summary>
    public static double DistanceNm(double lat1Deg, double lon1Deg, double lat2Deg, double lon2Deg)
    {
        double lat1 = ToRadians(lat1Deg);
        double lat2 = ToRadians(lat2Deg);
        double dLat = ToRadians(lat2Deg - lat1Deg);
        double dLon = ToRadians(lon2Deg - lon1Deg);

        double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                 + Math.Cos(lat1) * Math.Cos(lat2) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);

        return EarthRadiusNm * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180.0;
}

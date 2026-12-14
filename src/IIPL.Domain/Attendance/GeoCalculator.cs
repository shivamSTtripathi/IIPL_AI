using IIPL.Domain.Common;

namespace IIPL.Domain.Attendance;

public static class GeoCalculator
{
    /// <summary>Mean Earth radius (IUGG) in metres.</summary>
    public const double EarthRadiusMeters = 6_371_008.8;

    /// <summary>Great-circle distance in metres using the Haversine formula.</summary>
    public static double DistanceMeters(GeoPoint a, GeoPoint b)
    {
        var lat1 = ToRadians((double)a.Latitude);
        var lat2 = ToRadians((double)b.Latitude);
        var dLat = lat2 - lat1;
        var dLon = ToRadians((double)(b.Longitude - a.Longitude));

        var h = Math.Pow(Math.Sin(dLat / 2), 2) + (Math.Cos(lat1) * Math.Cos(lat2) * Math.Pow(Math.Sin(dLon / 2), 2));
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    private static double ToRadians(double degrees) => degrees * Math.PI / 180d;
}

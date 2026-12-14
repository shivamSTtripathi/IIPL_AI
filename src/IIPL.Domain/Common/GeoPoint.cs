namespace IIPL.Domain.Common;

/// <summary>A WGS-84 coordinate. Latitude and longitude are stored with 6 decimal places (~0.11 m).</summary>
public readonly record struct GeoPoint
{
    public GeoPoint(decimal latitude, decimal longitude)
    {
        if (latitude is < -90 or > 90)
        {
            throw new DomainException("Latitude must be between -90 and 90.");
        }

        if (longitude is < -180 or > 180)
        {
            throw new DomainException("Longitude must be between -180 and 180.");
        }

        Latitude = Math.Round(latitude, 6);
        Longitude = Math.Round(longitude, 6);
    }

    public decimal Latitude { get; }
    public decimal Longitude { get; }

    public override string ToString() =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{Latitude:0.000000}, {Longitude:0.000000}");
}

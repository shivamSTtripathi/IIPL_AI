using IIPL.Domain.Common;

namespace IIPL.Domain.Organization;

/// <summary>A physical office with a circular geofence used to validate office attendance.</summary>
public sealed class OfficeLocation : AuditableEntity
{
    public const int MinRadiusMeters = 20;
    public const int MaxRadiusMeters = 2000;

    private OfficeLocation() { }

    public OfficeLocation(string name, string? address, int? branchId, GeoPoint centre, int radiusMeters, int maxAccuracyMeters)
    {
        Update(name, address, branchId, centre, radiusMeters, maxAccuracyMeters);
        IsActive = true;
    }

    public string Name { get; private set; } = string.Empty;
    public string? Address { get; private set; }
    public int? BranchId { get; private set; }
    public Branch? Branch { get; private set; }
    public decimal Latitude { get; private set; }
    public decimal Longitude { get; private set; }
    public int RadiusMeters { get; private set; }
    public int MaxAccuracyMeters { get; private set; }
    public bool IsActive { get; private set; }

    public GeoPoint Centre => new(Latitude, Longitude);

    public void Update(string name, string? address, int? branchId, GeoPoint centre, int radiusMeters, int maxAccuracyMeters)
    {
        if (radiusMeters is < MinRadiusMeters or > MaxRadiusMeters)
        {
            throw new DomainException($"Geofence radius must be between {MinRadiusMeters} and {MaxRadiusMeters} metres.");
        }

        if (maxAccuracyMeters is < 5 or > 1000)
        {
            throw new DomainException("GPS accuracy threshold must be between 5 and 1000 metres.");
        }

        Name = Guard.Required(name, nameof(Name), 100);
        Address = Guard.Optional(address, nameof(Address), 300);
        BranchId = branchId;
        Latitude = centre.Latitude;
        Longitude = centre.Longitude;
        RadiusMeters = radiusMeters;
        MaxAccuracyMeters = maxAccuracyMeters;
    }

    public void SetActive(bool isActive) => IsActive = isActive;
}

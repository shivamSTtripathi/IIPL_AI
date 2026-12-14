using IIPL.Domain.Common;

namespace IIPL.Domain.Attendance;

/// <summary>Result of comparing a reported position with a target area.</summary>
public sealed record GeofenceAssessment(GeofenceStatus Status, decimal? DistanceMeters, VerificationStatus Verification, RiskFlags Flags)
{
    public static GeofenceAssessment NotApplicable { get; } = new(GeofenceStatus.NotApplicable, null, VerificationStatus.Unverified, RiskFlags.None);

    public GeofenceAssessment WithFlags(RiskFlags flags) => this with { Flags = Flags | flags };
}

public static class GeofenceEvaluator
{
    /// <summary>
    /// Evaluates a reported position against a circular area. Inside means the distance from the centre is
    /// within the radius. A reading whose accuracy exceeds <paramref name="maxAccuracyMeters"/> is marked
    /// LowAccuracy: it is recorded but not treated as verified.
    /// </summary>
    public static GeofenceAssessment Evaluate(GeoPoint? position, decimal? accuracyMeters, GeoPoint centre, int radiusMeters, int maxAccuracyMeters)
    {
        if (position is null)
        {
            return new GeofenceAssessment(GeofenceStatus.Unknown, null, VerificationStatus.Unverified, RiskFlags.NoLocation);
        }

        var distance = (decimal)GeoCalculator.DistanceMeters(position.Value, centre);
        var inside = distance <= radiusMeters;
        var flags = inside ? RiskFlags.None : RiskFlags.OutsideGeofence;
        var lowAccuracy = accuracyMeters is null || accuracyMeters > maxAccuracyMeters;
        if (lowAccuracy)
        {
            flags |= RiskFlags.LowAccuracy;
        }

        var verification = !inside
            ? VerificationStatus.Unverified
            : lowAccuracy ? VerificationStatus.LowAccuracy : VerificationStatus.Verified;

        return new GeofenceAssessment(inside ? GeofenceStatus.Inside : GeofenceStatus.Outside, Math.Round(distance, 2), verification, flags);
    }
}

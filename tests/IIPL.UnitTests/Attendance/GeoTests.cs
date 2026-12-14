using IIPL.Domain.Attendance;
using IIPL.Domain.Common;

namespace IIPL.UnitTests.Attendance;

public sealed class GeoTests
{
    private static readonly GeoPoint Office = new(28.613939m, 77.209023m);

    [Fact]
    public void Distance_between_known_points_is_close_to_reference()
    {
        // New Delhi (India Gate area) to Mumbai is about 1,150 km great-circle.
        var mumbai = new GeoPoint(19.075983m, 72.877655m);
        var km = GeoCalculator.DistanceMeters(Office, mumbai) / 1000;
        Assert.InRange(km, 1140, 1160);
    }

    [Fact]
    public void Same_point_has_zero_distance()
    {
        Assert.Equal(0, GeoCalculator.DistanceMeters(Office, Office), 3);
    }

    [Fact]
    public void Inside_with_good_accuracy_is_verified()
    {
        // ~55 m north
        var r = GeofenceEvaluator.Evaluate(new GeoPoint(28.614434m, 77.209023m), 20m, Office, 100, 50);
        Assert.Equal(GeofenceStatus.Inside, r.Status);
        Assert.Equal(VerificationStatus.Verified, r.Verification);
        Assert.Equal(RiskFlags.None, r.Flags);
        Assert.InRange(r.DistanceMeters!.Value, 50m, 60m);
    }

    [Fact]
    public void Inside_with_poor_accuracy_is_low_accuracy()
    {
        var r = GeofenceEvaluator.Evaluate(Office, 120m, Office, 100, 50);
        Assert.Equal(GeofenceStatus.Inside, r.Status);
        Assert.Equal(VerificationStatus.LowAccuracy, r.Verification);
        Assert.True(r.Flags.HasFlag(RiskFlags.LowAccuracy));
    }

    [Fact]
    public void Outside_radius_is_outside_and_unverified()
    {
        // ~220 m north
        var r = GeofenceEvaluator.Evaluate(new GeoPoint(28.615918m, 77.209023m), 10m, Office, 100, 50);
        Assert.Equal(GeofenceStatus.Outside, r.Status);
        Assert.Equal(VerificationStatus.Unverified, r.Verification);
        Assert.True(r.Flags.HasFlag(RiskFlags.OutsideGeofence));
    }

    [Fact]
    public void Missing_position_is_unknown()
    {
        var r = GeofenceEvaluator.Evaluate(null, null, Office, 100, 50);
        Assert.Equal(GeofenceStatus.Unknown, r.Status);
        Assert.True(r.Flags.HasFlag(RiskFlags.NoLocation));
    }

    [Theory]
    [InlineData(91, 0)]
    [InlineData(-91, 0)]
    [InlineData(0, 181)]
    public void Invalid_coordinates_are_rejected(double lat, double lng)
    {
        Assert.Throws<DomainException>(() => new GeoPoint((decimal)lat, (decimal)lng));
    }
}

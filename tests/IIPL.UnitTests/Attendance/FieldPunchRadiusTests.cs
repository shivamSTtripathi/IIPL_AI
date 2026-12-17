using IIPL.Domain.Common;
using IIPL.Domain.Field;

namespace IIPL.UnitTests.Attendance;

public sealed class FieldPunchRadiusTests
{
    private static readonly GeoPoint Site = new(28.613939m, 77.209023m);

    private static FieldAssignment Assignment(GeoPoint? destination) =>
        new(1, 2, "Client site", null, destination, FieldAssignment.DefaultRadiusMeters, "Audit", new DateOnly(2026, 12, 17), null, null);

    [Fact]
    public void Punch_within_150_m_of_the_visit_location_is_allowed()
    {
        // About 111 m north of the site (0.001 degree of latitude).
        Assert.True(Assignment(Site).IsWithinPunchRadius(new GeoPoint(28.614939m, 77.209023m)));
    }

    [Fact]
    public void Punch_more_than_150_m_away_is_refused()
    {
        // About 167 m north of the site.
        var away = new GeoPoint(28.615439m, 77.209023m);
        var assignment = Assignment(Site);
        Assert.InRange(assignment.DistanceFromDestination(away)!.Value, 160m, 175m);
        Assert.False(assignment.IsWithinPunchRadius(away));
    }

    [Fact]
    public void Punch_without_a_location_is_refused_when_the_visit_has_coordinates()
    {
        Assert.False(Assignment(Site).IsWithinPunchRadius(null));
    }

    [Fact]
    public void Visit_without_coordinates_does_not_restrict_the_punch()
    {
        Assert.True(Assignment(null).IsWithinPunchRadius(null));
        Assert.True(Assignment(null).IsWithinPunchRadius(new GeoPoint(19.0m, 72.8m)));
    }
}

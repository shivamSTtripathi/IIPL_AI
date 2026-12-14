using IIPL.Shared.Time;

namespace IIPL.UnitTests.Attendance;

public sealed class IndiaTimeTests
{
    [Fact]
    public void Ist_is_utc_plus_five_thirty()
    {
        var utc = new DateTime(2026, 12, 14, 4, 30, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 12, 14, 10, 0, 0), IndiaTime.ToIst(utc));
    }

    [Fact]
    public void Late_evening_utc_belongs_to_next_india_date()
    {
        var utc = new DateTime(2026, 12, 14, 19, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateOnly(2026, 12, 15), IndiaTime.DateOf(utc));
    }
}

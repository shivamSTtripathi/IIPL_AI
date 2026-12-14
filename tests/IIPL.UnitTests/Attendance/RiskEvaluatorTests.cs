using IIPL.Domain.Attendance;
using IIPL.Domain.Common;

namespace IIPL.UnitTests.Attendance;

public sealed class RiskEvaluatorTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 5, 0, 0, DateTimeKind.Utc);
    private static readonly GeoPoint Delhi = new(28.613939m, 77.209023m);
    private static readonly GeoPoint Mumbai = new(19.075983m, 72.877655m);

    [Fact]
    public void Normal_event_has_no_flags()
    {
        var flags = RiskEvaluator.Evaluate(new RiskContext(Now, Now.AddSeconds(5), Delhi, "a", Now.AddHours(-8), Delhi, "a"));
        Assert.Equal(RiskFlags.None, flags);
    }

    [Fact]
    public void Clock_skew_over_five_minutes_is_flagged()
    {
        var flags = RiskEvaluator.Evaluate(new RiskContext(Now, Now.AddMinutes(-6), null, null, null, null, null));
        Assert.Equal(RiskFlags.ClockSkew, flags);
    }

    [Fact]
    public void Different_device_is_flagged()
    {
        var flags = RiskEvaluator.Evaluate(new RiskContext(Now, null, null, "new", null, null, "old"));
        Assert.Equal(RiskFlags.DeviceChanged, flags);
    }

    [Fact]
    public void Impossible_travel_is_flagged()
    {
        // Delhi to Mumbai in one hour
        var flags = RiskEvaluator.Evaluate(new RiskContext(Now, null, Mumbai, null, Now.AddHours(-1), Delhi, null));
        Assert.Equal(RiskFlags.ImplausibleSpeed, flags);
    }

    [Fact]
    public void Gps_jitter_is_not_flagged()
    {
        var nearby = new GeoPoint(28.614100m, 77.209100m);
        var flags = RiskEvaluator.Evaluate(new RiskContext(Now, null, nearby, null, Now.AddSeconds(-30), Delhi, null));
        Assert.Equal(RiskFlags.None, flags);
    }
}

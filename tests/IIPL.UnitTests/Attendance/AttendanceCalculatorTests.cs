using IIPL.Domain.Attendance;
using IIPL.Shared.Time;

namespace IIPL.UnitTests.Attendance;

/// <summary>SRS acceptance scenarios AC-01 … for a 10:00–18:00 shift, 10 min grace, half day below 240 min, 60 min break.</summary>
public sealed class AttendanceCalculatorTests
{
    private static readonly ShiftRule Shift = new(new TimeOnly(10, 0), new TimeOnly(18, 0), 10, 240, 60);
    private static readonly DateOnly Day = new(2026, 12, 14);

    private static AttendanceEventSnapshot In(int h, int m, AttendanceMethod method = AttendanceMethod.OfficeGps, RiskFlags flags = RiskFlags.None) =>
        new(AttendanceEventType.CheckIn, method, IndiaTime.ToUtc(Day, new TimeOnly(h, m)), flags);

    private static AttendanceEventSnapshot Out(int h, int m) =>
        new(AttendanceEventType.CheckOut, AttendanceMethod.OfficeGps, IndiaTime.ToUtc(Day, new TimeOnly(h, m)), RiskFlags.None);

    private static AttendanceSummary Calc(bool closed, bool weeklyOff = false, params AttendanceEventSnapshot[] events) =>
        AttendanceCalculator.Calculate(Shift, Day, events, weeklyOff, closed);

    [Fact]
    public void On_time_full_day_is_present_with_break_deducted()
    {
        var s = Calc(false, false, In(9, 55), Out(18, 5));

        Assert.Equal(AttendanceStatus.Present, s.Status);
        Assert.Equal(0, s.LateMinutes);
        Assert.Equal(0, s.EarlyLeaveMinutes);
        Assert.Equal(490 - 60, s.WorkedMinutes);
        Assert.Equal(60, s.BreakMinutes);
    }

    [Fact]
    public void Arrival_within_grace_is_not_late()
    {
        var s = Calc(false, false, In(10, 10), Out(18, 0));
        Assert.Equal(AttendanceStatus.Present, s.Status);
        Assert.Equal(0, s.LateMinutes);
    }

    [Fact]
    public void Arrival_after_grace_is_late_counted_from_shift_start()
    {
        var s = Calc(false, false, In(10, 11), Out(18, 0));
        Assert.Equal(AttendanceStatus.Late, s.Status);
        Assert.Equal(11, s.LateMinutes);
    }

    [Fact]
    public void Short_day_is_half_day()
    {
        var s = Calc(false, false, In(10, 0), Out(13, 0));
        Assert.Equal(AttendanceStatus.HalfDay, s.Status);
        Assert.Equal(180, s.WorkedMinutes);
        Assert.Equal(300, s.EarlyLeaveMinutes);
    }

    [Fact]
    public void Open_session_during_the_day_counts_as_present_not_early_leave()
    {
        var s = Calc(false, false, In(10, 0));
        Assert.Equal(AttendanceStatus.Present, s.Status);
        Assert.NotNull(s.OpenSessionStartUtc);
        Assert.Equal(0, s.EarlyLeaveMinutes);
        Assert.False(s.IsClosed);
    }

    [Fact]
    public void Open_session_at_day_close_is_incomplete()
    {
        var s = Calc(true, false, In(10, 0));
        Assert.Equal(AttendanceStatus.Incomplete, s.Status);
        Assert.True(s.IsClosed);
    }

    [Fact]
    public void No_events_is_absent_or_weekly_off()
    {
        Assert.Equal(AttendanceStatus.Absent, Calc(true).Status);
        Assert.Equal(AttendanceStatus.WeeklyOff, Calc(true, weeklyOff: true).Status);
    }

    [Fact]
    public void Multiple_sessions_sum_and_gap_counts_as_break()
    {
        var s = Calc(false, false, In(10, 0), Out(13, 0), In(14, 0), Out(18, 0));
        Assert.Equal(420, s.WorkedMinutes);
        Assert.Equal(60, s.BreakMinutes);
        Assert.Equal(AttendanceStatus.Present, s.Status);
    }

    [Fact]
    public void Duplicate_check_in_while_open_is_ignored()
    {
        var s = Calc(false, false, In(10, 0), In(10, 30), Out(15, 0));
        Assert.Equal(s.FirstCheckInUtc, IndiaTime.ToUtc(Day, new TimeOnly(10, 0)));
        Assert.Equal(300, s.WorkedMinutes);
    }

    [Fact]
    public void Field_check_in_gives_field_duty()
    {
        var s = Calc(false, false, In(10, 0, AttendanceMethod.Field), Out(18, 0));
        Assert.Equal(AttendanceStatus.FieldDuty, s.Status);
    }

    [Fact]
    public void Overtime_is_worked_beyond_scheduled_minutes()
    {
        var s = Calc(false, false, In(10, 0), Out(20, 0));
        Assert.Equal(600 - 60, s.WorkedMinutes);
        Assert.Equal(540 - 420, s.OvertimeMinutes);
    }

    [Fact]
    public void Risk_flags_on_any_event_mark_the_day()
    {
        var s = Calc(false, false, In(10, 0, flags: RiskFlags.DeviceChanged), Out(18, 0));
        Assert.True(s.HasRiskFlags);
    }

    [Fact]
    public void Result_is_independent_of_event_order()
    {
        var a = Calc(false, false, In(10, 0), Out(13, 0), In(14, 0), Out(18, 0));
        var b = Calc(false, false, Out(18, 0), In(14, 0), Out(13, 0), In(10, 0));
        Assert.Equal(a, b);
    }
}

using IIPL.Domain.Common;
using IIPL.Domain.Leave;
using IIPL.Domain.Scheduling;

namespace IIPL.UnitTests.Leave;

public sealed class LeaveDayCalculatorTests
{
    // 26 Jan 2026 (Monday) is Republic Day; 25 Jan 2026 is a Sunday.
    private static readonly HashSet<DateOnly> Holidays = [new(2026, 1, 26)];

    private static LeaveDayPlan Build(DateOnly start, LeaveSession startSession, DateOnly end, LeaveSession endSession, bool exclude = true) =>
        LeaveDayCalculator.Build(start, startSession, end, endSession, WeekDays.Sunday, Holidays, exclude, exclude);

    [Fact]
    public void Sundays_and_holidays_are_not_charged()
    {
        // Fri 23 – Mon 26 Jan: Fri and Sat are charged, Sunday is a weekly off, Monday is a holiday.
        var plan = Build(new(2026, 1, 23), LeaveSession.FullDay, new(2026, 1, 26), LeaveSession.FullDay);

        Assert.Equal(4, plan.CalendarDays);
        Assert.Equal(2m, plan.ChargeableDays);
        Assert.All(plan.Slots.Where(s => s.Date == new DateOnly(2026, 1, 25)), s => Assert.Equal(NonChargeableReason.WeeklyOff, s.Reason));
        Assert.All(plan.Slots.Where(s => s.Date == new DateOnly(2026, 1, 26)), s => Assert.Equal(NonChargeableReason.Holiday, s.Reason));
    }

    [Fact]
    public void Leave_types_that_do_not_exclude_offs_charge_every_day()
    {
        var plan = Build(new(2026, 1, 23), LeaveSession.FullDay, new(2026, 1, 26), LeaveSession.FullDay, exclude: false);
        Assert.Equal(4m, plan.ChargeableDays);
    }

    [Fact]
    public void A_holiday_on_a_weekly_off_is_reported_once_as_a_weekly_off()
    {
        var sundayHoliday = new HashSet<DateOnly> { new(2026, 1, 25) };
        var plan = LeaveDayCalculator.Build(new(2026, 1, 25), LeaveSession.FullDay, new(2026, 1, 25), LeaveSession.FullDay, WeekDays.Sunday,
            sundayHoliday, true, true);

        Assert.Equal(0m, plan.ChargeableDays);
        Assert.All(plan.Slots, s => Assert.Equal(NonChargeableReason.WeeklyOff, s.Reason));
    }

    [Theory]
    [InlineData(LeaveSession.FirstHalf, DayHalf.FirstHalf)]
    [InlineData(LeaveSession.SecondHalf, DayHalf.SecondHalf)]
    public void Single_half_day(LeaveSession session, DayHalf half)
    {
        var plan = Build(new(2026, 1, 22), session, new(2026, 1, 22), session);

        Assert.Equal(0.5m, plan.ChargeableDays);
        Assert.True(plan.IsHalfDayRequest);
        Assert.Equal(half, Assert.Single(plan.Slots).Half);
    }

    [Fact]
    public void Multi_day_can_start_after_lunch_and_end_before_lunch()
    {
        // Thu 22 second half + Fri 23 first half = 1 day.
        var plan = Build(new(2026, 1, 22), LeaveSession.SecondHalf, new(2026, 1, 23), LeaveSession.FirstHalf);
        Assert.Equal(1m, plan.ChargeableDays);
        Assert.Equal(2, plan.Slots.Count);
    }

    [Fact]
    public void Invalid_sessions_are_refused()
    {
        Assert.Throws<DomainException>(() => Build(new(2026, 1, 22), LeaveSession.FirstHalf, new(2026, 1, 22), LeaveSession.SecondHalf));
        Assert.Throws<DomainException>(() => Build(new(2026, 1, 22), LeaveSession.FirstHalf, new(2026, 1, 23), LeaveSession.FullDay));
        Assert.Throws<DomainException>(() => Build(new(2026, 1, 22), LeaveSession.FullDay, new(2026, 1, 23), LeaveSession.SecondHalf));
        Assert.Throws<DomainException>(() => Build(new(2026, 1, 23), LeaveSession.FullDay, new(2026, 1, 22), LeaveSession.FullDay));
    }

    [Fact]
    public void Leap_day_is_a_normal_day()
    {
        // Mon 28 Feb – Wed 1 Mar 2028 includes 29 Feb (a Tuesday).
        var plan = Build(new(2028, 2, 28), LeaveSession.FullDay, new(2028, 3, 1), LeaveSession.FullDay);
        Assert.Equal(3, plan.CalendarDays);
        Assert.Equal(3m, plan.ChargeableDays);
        Assert.Contains(plan.Slots, s => s.Date == new DateOnly(2028, 2, 29));
    }

    [Fact]
    public void Configurable_weekly_offs_are_respected()
    {
        // Saturday and Sunday off: Fri 23 – Mon 26 Jan without holidays = Fri + Mon.
        var plan = LeaveDayCalculator.Build(new(2026, 1, 23), LeaveSession.FullDay, new(2026, 1, 26), LeaveSession.FullDay,
            WeekDays.Saturday | WeekDays.Sunday, new HashSet<DateOnly>(), true, true);
        Assert.Equal(2m, plan.ChargeableDays);
    }
}

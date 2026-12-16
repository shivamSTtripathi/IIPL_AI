using IIPL.Domain.Leave;
using IIPL.Domain.Scheduling;

namespace IIPL.UnitTests.Leave;

public sealed class WorkingDayCalculatorTests
{
    /// <summary>The 2026 company holiday list.</summary>
    public static readonly DateOnly[] Holidays2026 =
    [
        new(2026, 1, 26), new(2026, 3, 4), new(2026, 3, 5), new(2026, 3, 21), new(2026, 8, 15), new(2026, 8, 28),
        new(2026, 10, 2), new(2026, 10, 20), new(2026, 11, 9), new(2026, 11, 11), new(2026, 12, 25),
    ];

    [Fact]
    public void Working_days_2026_with_Sunday_off()
    {
        int[] expected = [26, 24, 23, 26, 26, 26, 27, 24, 26, 25, 23, 26];

        var year = WorkingDayCalculator.ForYear(2026, WeekDays.Sunday, Holidays2026);

        Assert.Equal(expected, year.Select(m => m.WorkingDays));
        Assert.Equal(302, year.Sum(m => m.WorkingDays));
        Assert.Equal(52, year.Sum(m => m.WeeklyOffDays));
        Assert.Equal(11, year.Sum(m => m.Holidays));
    }

    [Fact]
    public void January_2026_breakdown()
    {
        var jan = WorkingDayCalculator.ForMonth(2026, 1, WeekDays.Sunday, Holidays2026);

        Assert.Equal(31, jan.CalendarDays);
        Assert.Equal(4, jan.WeeklyOffDays);
        Assert.Equal(1, jan.Holidays);
        Assert.Equal(5, jan.NonWorkingDays);
        Assert.Equal(26, jan.WorkingDays);
    }

    [Fact]
    public void A_holiday_on_a_Sunday_is_counted_once()
    {
        // 4 Jan 2026 is a Sunday.
        var month = WorkingDayCalculator.ForMonth(2026, 1, WeekDays.Sunday, [new(2026, 1, 4)]);

        Assert.Equal(1, month.HolidaysOnWeeklyOff);
        Assert.Equal(4, month.NonWorkingDays);
        Assert.Equal(27, month.WorkingDays);
    }

    [Fact]
    public void Leap_February_has_29_days()
    {
        var feb = WorkingDayCalculator.ForMonth(2028, 2, WeekDays.Sunday, []);
        Assert.Equal(29, feb.CalendarDays);
        Assert.Equal(25, feb.WorkingDays);
    }

    [Fact]
    public void Saturday_off_needs_only_a_setting_change()
    {
        var jan = WorkingDayCalculator.ForMonth(2026, 1, WeekDays.Saturday | WeekDays.Sunday, Holidays2026);
        Assert.Equal(9, jan.WeeklyOffDays);
        Assert.Equal(21, jan.WorkingDays);
    }
}

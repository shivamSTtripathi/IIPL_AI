using IIPL.Domain.Common;
using IIPL.Domain.Scheduling;

namespace IIPL.Domain.Leave;

/// <summary>Working-day figures for one month. Calculated, never stored, and independent of anyone's attendance.</summary>
public sealed record MonthlyWorkingDays(
    int Year,
    int Month,
    int CalendarDays,
    int WeeklyOffDays,
    int Holidays,
    int HolidaysOnWeeklyOff,
    int NonWorkingDays,
    int WorkingDays);

/// <summary>
/// Working days = calendar days − weekly-off days − holidays that fall on a working (non weekly-off) day.
/// A holiday on a weekly off (e.g. a Sunday) is counted once. Weekly offs are configurable (Sunday by default),
/// so extra offs such as Saturdays only need a settings change.
/// </summary>
public static class WorkingDayCalculator
{
    public static MonthlyWorkingDays ForMonth(int year, int month, WeekDays weeklyOffDays, IEnumerable<DateOnly> holidays)
    {
        ArgumentNullException.ThrowIfNull(holidays);
        if (year is < 1900 or > 2200 || month is < 1 or > 12)
        {
            throw new DomainException("Year or month is out of range.");
        }

        var daysInMonth = DateTime.DaysInMonth(year, month);
        var first = new DateOnly(year, month, 1);
        var last = new DateOnly(year, month, daysInMonth);
        var monthHolidays = holidays.Where(d => d >= first && d <= last).Distinct().ToList();

        var weeklyOffs = 0;
        for (var d = first; d <= last; d = d.AddDays(1))
        {
            if (weeklyOffDays.Contains(d.DayOfWeek))
            {
                weeklyOffs++;
            }
        }

        var onWeeklyOff = monthHolidays.Count(d => weeklyOffDays.Contains(d.DayOfWeek));
        var nonWorking = weeklyOffs + monthHolidays.Count - onWeeklyOff;
        return new MonthlyWorkingDays(year, month, daysInMonth, weeklyOffs, monthHolidays.Count, onWeeklyOff, nonWorking, daysInMonth - nonWorking);
    }

    public static IReadOnlyList<MonthlyWorkingDays> ForYear(int year, WeekDays weeklyOffDays, IReadOnlyCollection<DateOnly> holidays) =>
        Enumerable.Range(1, 12).Select(m => ForMonth(year, m, weeklyOffDays, holidays)).ToList();
}

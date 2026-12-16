using IIPL.Domain.Common;
using IIPL.Domain.Scheduling;

namespace IIPL.Domain.Leave;

/// <summary>One half-day covered by a leave request.</summary>
public sealed record LeaveDaySlot(DateOnly Date, DayHalf Half, bool IsChargeable, NonChargeableReason Reason);

/// <summary>The half-days a request covers and how many of them are charged.</summary>
public sealed record LeaveDayPlan(IReadOnlyList<LeaveDaySlot> Slots, int CalendarDays, decimal ChargeableDays)
{
    public bool IsHalfDayRequest => Slots.Count == 1;
}

/// <summary>
/// Turns a date range into half-day slots and decides which are chargeable. Never assumes that every selected date is a leave day:
/// weekly offs and company holidays are left uncharged when the leave type says so.
/// </summary>
public static class LeaveDayCalculator
{
    /// <summary>Longest single application, in calendar days.</summary>
    public const int MaxRangeDays = 366;

    /// <param name="start">First date.</param>
    /// <param name="startSession">Same-day request: the part of the day (FullDay, FirstHalf or SecondHalf). Multi-day: FullDay, or SecondHalf to start after lunch.</param>
    /// <param name="end">Last date.</param>
    /// <param name="endSession">Same-day request: must equal <paramref name="startSession"/>. Multi-day: FullDay, or FirstHalf to return after lunch.</param>
    /// <param name="weeklyOffDays">The employee's weekly offs (Sunday by default).</param>
    /// <param name="holidays">Applicable non-optional company holidays.</param>
    /// <param name="excludeWeeklyOffs">Leave type rule: weekly offs are not charged.</param>
    /// <param name="excludeHolidays">Leave type rule: holidays are not charged.</param>
    public static LeaveDayPlan Build(DateOnly start, LeaveSession startSession, DateOnly end, LeaveSession endSession, WeekDays weeklyOffDays,
        IReadOnlySet<DateOnly> holidays, bool excludeWeeklyOffs, bool excludeHolidays)
    {
        ArgumentNullException.ThrowIfNull(holidays);
        if (end < start)
        {
            throw new DomainException("The end date must be on or after the start date.");
        }

        var calendarDays = end.DayNumber - start.DayNumber + 1;
        if (calendarDays > MaxRangeDays)
        {
            throw new DomainException($"A single application cannot cover more than {MaxRangeDays} days.");
        }

        if (!Enum.IsDefined(startSession) || !Enum.IsDefined(endSession))
        {
            throw new DomainException("Unknown leave session.");
        }

        if (start == end)
        {
            if (startSession != endSession)
            {
                throw new DomainException("For a single day, choose one session: full day, first half or second half.");
            }
        }
        else
        {
            if (startSession == LeaveSession.FirstHalf)
            {
                throw new DomainException("A leave of several days can start with the full day or the second half only.");
            }

            if (endSession == LeaveSession.SecondHalf)
            {
                throw new DomainException("A leave of several days can end with the full day or the first half only.");
            }
        }

        var slots = new List<LeaveDaySlot>(calendarDays * 2);
        for (var date = start; date <= end; date = date.AddDays(1))
        {
            var session = date == start ? startSession : date == end ? endSession : LeaveSession.FullDay;
            var reason = ReasonFor(date, weeklyOffDays, holidays, excludeWeeklyOffs, excludeHolidays);
            if (session is LeaveSession.FullDay or LeaveSession.FirstHalf)
            {
                slots.Add(new LeaveDaySlot(date, DayHalf.FirstHalf, reason == NonChargeableReason.None, reason));
            }

            if (session is LeaveSession.FullDay or LeaveSession.SecondHalf)
            {
                slots.Add(new LeaveDaySlot(date, DayHalf.SecondHalf, reason == NonChargeableReason.None, reason));
            }
        }

        var chargeable = slots.Count(s => s.IsChargeable) * 0.5m;
        return new LeaveDayPlan(slots, calendarDays, chargeable);
    }

    private static NonChargeableReason ReasonFor(DateOnly date, WeekDays weeklyOffDays, IReadOnlySet<DateOnly> holidays, bool excludeWeeklyOffs, bool excludeHolidays)
    {
        // A holiday on a weekly off is reported as a weekly off, so it is never counted twice.
        if (excludeWeeklyOffs && weeklyOffDays.Contains(date.DayOfWeek))
        {
            return NonChargeableReason.WeeklyOff;
        }

        return excludeHolidays && holidays.Contains(date) ? NonChargeableReason.Holiday : NonChargeableReason.None;
    }
}

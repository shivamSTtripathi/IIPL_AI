using IIPL.Domain.Scheduling;
using IIPL.Shared.Time;

namespace IIPL.Domain.Attendance;

/// <summary>Minimal view of an event needed for calculations.</summary>
public sealed record AttendanceEventSnapshot(AttendanceEventType EventType, AttendanceMethod Method, DateTime OccurredAtUtc, RiskFlags RiskFlags);

/// <summary>Shift rules needed for calculations (decoupled from the Shift entity for testability).</summary>
public sealed record ShiftRule(TimeOnly StartTime, TimeOnly EndTime, int GraceMinutes, int HalfDayThresholdMinutes, int BreakMinutes)
{
    /// <summary>Worked time above which the unpaid break allowance is deducted (if not already taken as a gap).</summary>
    public const int BreakDeductionThresholdMinutes = 300;

    public int ScheduledWorkMinutes => Math.Max(0, (int)(EndTime - StartTime).TotalMinutes - BreakMinutes);

    public static ShiftRule From(Shift shift) =>
        new(shift.StartTime, shift.EndTime, shift.GraceMinutes, shift.HalfDayThresholdMinutes, shift.BreakMinutes);
}

public sealed record AttendanceSummary(
    DateTime? FirstCheckInUtc,
    DateTime? LastCheckOutUtc,
    DateTime? OpenSessionStartUtc,
    int WorkedMinutes,
    int BreakMinutes,
    int LateMinutes,
    int EarlyLeaveMinutes,
    int OvertimeMinutes,
    AttendanceStatus Status,
    AttendanceMethod? PrimaryMethod,
    bool HasRiskFlags,
    bool IsClosed,
    DateTime? LastEventUtc);

/// <summary>
/// Deterministic daily attendance rules (SRS FR-130 – FR-141). Pure function: same input, same output.
/// </summary>
public static class AttendanceCalculator
{
    /// <param name="date">Attendance date (India calendar date).</param>
    /// <param name="events">That day's events in any order.</param>
    /// <param name="isWeeklyOff">Whether the date is a weekly off for the employee.</param>
    /// <param name="dayClosed">True once the day has ended and is being finalised by the end-of-day job.</param>
    public static AttendanceSummary Calculate(ShiftRule shift, DateOnly date, IReadOnlyCollection<AttendanceEventSnapshot> events, bool isWeeklyOff, bool dayClosed)
    {
        var ordered = events
            .Where(e => e.EventType is AttendanceEventType.CheckIn or AttendanceEventType.CheckOut)
            .OrderBy(e => e.OccurredAtUtc)
            .ToList();

        if (ordered.Count == 0)
        {
            var emptyStatus = isWeeklyOff ? AttendanceStatus.WeeklyOff : AttendanceStatus.Absent;
            return new AttendanceSummary(null, null, null, 0, 0, 0, 0, 0, emptyStatus, null, false, dayClosed, null);
        }

        DateTime? openStart = null;
        DateTime? firstIn = null;
        DateTime? lastOut = null;
        var workedRaw = TimeSpan.Zero;
        AttendanceMethod? primaryMethod = null;

        foreach (var e in ordered)
        {
            if (e.EventType == AttendanceEventType.CheckIn)
            {
                if (openStart is null)
                {
                    openStart = e.OccurredAtUtc;
                    firstIn ??= e.OccurredAtUtc;
                    primaryMethod ??= e.Method;
                }
            }
            else if (openStart is not null)
            {
                workedRaw += e.OccurredAtUtc - openStart.Value;
                lastOut = e.OccurredAtUtc;
                openStart = null;
            }
        }

        var workedRawMinutes = (int)Math.Floor(workedRaw.TotalMinutes);

        // Break: gaps between sessions count as break. If a long day had less break than the allowance,
        // the remaining allowance is deducted (unpaid break policy) until the break module exists.
        var gapMinutes = firstIn.HasValue && lastOut.HasValue
            ? Math.Max(0, (int)Math.Floor((lastOut.Value - firstIn.Value).TotalMinutes) - workedRawMinutes)
            : 0;
        var deduction = workedRawMinutes > ShiftRule.BreakDeductionThresholdMinutes && gapMinutes < shift.BreakMinutes
            ? shift.BreakMinutes - gapMinutes
            : 0;
        var workedMinutes = Math.Max(0, workedRawMinutes - deduction);
        var breakMinutes = gapMinutes + deduction;

        var shiftStartUtc = IndiaTime.ToUtc(date, shift.StartTime);
        var shiftEndUtc = IndiaTime.ToUtc(date, shift.EndTime);

        var lateMinutes = 0;
        if (firstIn.HasValue && firstIn.Value > shiftStartUtc.AddMinutes(shift.GraceMinutes))
        {
            lateMinutes = (int)Math.Floor((firstIn.Value - shiftStartUtc).TotalMinutes);
        }

        var isOpen = openStart.HasValue;
        var earlyLeaveMinutes = 0;
        if (!isOpen && lastOut.HasValue && lastOut.Value < shiftEndUtc)
        {
            earlyLeaveMinutes = (int)Math.Ceiling((shiftEndUtc - lastOut.Value).TotalMinutes);
        }

        var overtimeMinutes = Math.Max(0, workedMinutes - shift.ScheduledWorkMinutes);
        var hasRisk = events.Any(e => e.RiskFlags != RiskFlags.None);
        var isLate = lateMinutes > 0;

        AttendanceStatus status;
        if (isOpen && dayClosed)
        {
            status = AttendanceStatus.Incomplete;
        }
        else if (isOpen)
        {
            status = primaryMethod == AttendanceMethod.Field ? AttendanceStatus.FieldDuty
                : isLate ? AttendanceStatus.Late : AttendanceStatus.Present;
        }
        else if (workedMinutes < shift.HalfDayThresholdMinutes)
        {
            status = AttendanceStatus.HalfDay;
        }
        else if (primaryMethod == AttendanceMethod.Field)
        {
            status = AttendanceStatus.FieldDuty;
        }
        else if (primaryMethod == AttendanceMethod.Remote)
        {
            status = AttendanceStatus.WorkFromHome;
        }
        else
        {
            status = isLate ? AttendanceStatus.Late : AttendanceStatus.Present;
        }

        return new AttendanceSummary(
            firstIn,
            lastOut,
            isOpen ? openStart : null,
            workedMinutes,
            breakMinutes,
            lateMinutes,
            earlyLeaveMinutes,
            overtimeMinutes,
            status,
            primaryMethod,
            hasRisk,
            dayClosed,
            ordered[^1].OccurredAtUtc);
    }
}

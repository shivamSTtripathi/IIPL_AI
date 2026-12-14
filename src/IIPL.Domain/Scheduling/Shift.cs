using IIPL.Domain.Common;

namespace IIPL.Domain.Scheduling;

/// <summary>Working-hour rules. Times are local India time. Overnight shifts are not supported in R1.</summary>
public sealed class Shift : AuditableEntity
{
    private Shift() { }

    public Shift(string name, TimeOnly startTime, TimeOnly endTime, int graceMinutes, int halfDayThresholdMinutes, int breakMinutes, WeekDays weeklyOffDays)
    {
        Update(name, startTime, endTime, graceMinutes, halfDayThresholdMinutes, breakMinutes, weeklyOffDays);
        IsActive = true;
    }

    public string Name { get; private set; } = string.Empty;
    public TimeOnly StartTime { get; private set; }
    public TimeOnly EndTime { get; private set; }
    public int GraceMinutes { get; private set; }
    public int HalfDayThresholdMinutes { get; private set; }
    public int BreakMinutes { get; private set; }
    public WeekDays WeeklyOffDays { get; private set; }
    public bool IsDefault { get; private set; }
    public bool IsActive { get; private set; }

    public int SpanMinutes => (int)(EndTime - StartTime).TotalMinutes;

    /// <summary>Expected working minutes: shift span less the break allowance.</summary>
    public int ScheduledWorkMinutes => Math.Max(0, SpanMinutes - BreakMinutes);

    public static Shift CreateStandard() =>
        new("General Shift (10 AM – 6 PM)", new TimeOnly(10, 0), new TimeOnly(18, 0), 10, 240, 60, WeekDays.Sunday);

    public void Update(string name, TimeOnly startTime, TimeOnly endTime, int graceMinutes, int halfDayThresholdMinutes, int breakMinutes, WeekDays weeklyOffDays)
    {
        if (endTime <= startTime)
        {
            throw new DomainException("Shift end time must be after start time (overnight shifts are not supported).");
        }

        var span = (int)(endTime - startTime).TotalMinutes;
        if (graceMinutes is < 0 or > 120)
        {
            throw new DomainException("Grace period must be between 0 and 120 minutes.");
        }

        if (breakMinutes < 0 || breakMinutes >= span)
        {
            throw new DomainException("Break minutes must be zero or more and shorter than the shift.");
        }

        if (halfDayThresholdMinutes <= 0 || halfDayThresholdMinutes > span)
        {
            throw new DomainException("Half-day threshold must be positive and not longer than the shift.");
        }

        Name = Guard.Required(name, nameof(Name), 100);
        StartTime = startTime;
        EndTime = endTime;
        GraceMinutes = graceMinutes;
        HalfDayThresholdMinutes = halfDayThresholdMinutes;
        BreakMinutes = breakMinutes;
        WeeklyOffDays = weeklyOffDays;
    }

    public bool IsWeeklyOff(DateOnly date) => WeeklyOffDays.Contains(date.DayOfWeek);

    public void MarkDefault(bool isDefault) => IsDefault = isDefault;

    public void SetActive(bool isActive) => IsActive = isActive;
}

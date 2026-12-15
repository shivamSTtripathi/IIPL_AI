namespace IIPL.Application.ProjectReports;

/// <summary>Pure date rules used by the reports (Phase 2, Step 9). All dates are IST calendar dates.</summary>
public static class ReportCalculations
{
    /// <summary>
    /// Days late: an open item past its due date is late by today − due; a completed item by completedOn − due. Null when not late
    /// or without a due date.
    /// </summary>
    public static int? DaysLate(DateOnly? due, DateOnly? completedOn, bool isOpen, DateOnly today)
    {
        if (due is not { } d)
        {
            return null;
        }

        var reference = completedOn ?? (isOpen ? today : (DateOnly?)null);
        if (reference is not { } r)
        {
            return null;
        }

        var days = r.DayNumber - d.DayNumber;
        return days > 0 ? days : null;
    }

    /// <summary>Finished by its due date: null while open or without a due date.</summary>
    public static bool? OnTime(DateOnly? due, DateOnly? completedOn) =>
        due is { } d && completedOn is { } c ? c <= d : null;

    /// <summary>The reporting period: what was given (a missing end is today), or the default number of days up to today, or all time.</summary>
    public static (DateOnly? From, DateOnly? To) Period(DateOnly? from, DateOnly? to, int defaultDays, DateOnly today)
    {
        if (from is null && to is null)
        {
            return defaultDays > 0 ? (today.AddDays(1 - defaultDays), today) : (null, null);
        }

        return (from, to ?? today);
    }

    public static bool InPeriod(DateOnly date, DateOnly? from, DateOnly? to) => (from is null || date >= from) && (to is null || date <= to);

    public static int? Percent(int part, int whole) => whole == 0 ? null : (int)Math.Round(100m * part / whole, MidpointRounding.AwayFromZero);
}

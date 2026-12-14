namespace IIPL.Shared.Time;

/// <summary>
/// Converts between UTC (storage) and Indian Standard Time (presentation and attendance dates).
/// All timestamps are stored in UTC; attendance dates and shift rules are evaluated in IST.
/// </summary>
public static class IndiaTime
{
    public const string TimeZoneId = "Asia/Kolkata";

    public static TimeZoneInfo Zone { get; } = ResolveZone();

    public static DateTime ToIst(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    public static DateTime ToUtc(DateTime ist) =>
        TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(ist, DateTimeKind.Unspecified), Zone);

    public static DateOnly DateOf(DateTime utc) => DateOnly.FromDateTime(ToIst(utc));

    /// <summary>UTC instant for a given IST calendar date and local time of day.</summary>
    public static DateTime ToUtc(DateOnly date, TimeOnly time) => ToUtc(date.ToDateTime(time));

    /// <summary>UTC range [start, end) covering the IST calendar day.</summary>
    public static (DateTime StartUtc, DateTime EndUtc) DayRangeUtc(DateOnly date) =>
        (ToUtc(date, TimeOnly.MinValue), ToUtc(date.AddDays(1), TimeOnly.MinValue));

    public static string Format(DateTime? utc, string format = "dd-MM-yyyy hh:mm tt") =>
        utc is null ? "—" : ToIst(utc.Value).ToString(format, System.Globalization.CultureInfo.InvariantCulture);

    private static TimeZoneInfo ResolveZone()
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
        }
    }
}

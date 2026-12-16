using System.Globalization;
using IIPL.Domain.Leave;

namespace IIPL.Web.Infrastructure;

/// <summary>Display helpers for leave dates and sessions.</summary>
public static class LeaveFormat
{
    public static string Session(LeaveSession session) => session switch
    {
        LeaveSession.FirstHalf => "first half",
        LeaveSession.SecondHalf => "second half",
        _ => "full day",
    };

    public static string Range(DateOnly start, LeaveSession startSession, DateOnly end, LeaveSession endSession)
    {
        var inv = CultureInfo.InvariantCulture;
        if (start == end)
        {
            var day = start.ToString("ddd, dd MMM yyyy", inv);
            return startSession == LeaveSession.FullDay ? day : $"{day} ({Session(startSession)})";
        }

        var from = start.ToString(start.Year == end.Year ? "dd MMM" : "dd MMM yyyy", inv) + (startSession == LeaveSession.SecondHalf ? " (from second half)" : "");
        var to = end.ToString("dd MMM yyyy", inv) + (endSession == LeaveSession.FirstHalf ? " (until first half)" : "");
        return $"{from} – {to}";
    }

    public static string Half(DayHalf half) => half == DayHalf.FirstHalf ? "First half" : "Second half";

    public static string Tier(LeaveRouteTier tier) => tier == LeaveRouteTier.Escalated ? "Super Admin" : "HR";

    /// <summary>The base64 row version posted back by a form; null when missing or malformed (the service then rejects a stale decision).</summary>
    public static byte[]? DecodeRowVersion(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        try
        {
            return Convert.FromBase64String(value);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}

using IIPL.Domain.Common;

namespace IIPL.Domain.Attendance;

/// <summary>Context for evaluating additional risk indicators on a new event.</summary>
public sealed record RiskContext(
    DateTime ServerTimeUtc,
    DateTime? ClientTimeUtc,
    GeoPoint? Position,
    string? DeviceRefHash,
    DateTime? PreviousEventUtc,
    GeoPoint? PreviousPosition,
    string? PreviousDeviceRefHash);

public static class RiskEvaluator
{
    public const double ImplausibleSpeedKmh = 150;
    public static readonly TimeSpan MaxClockSkew = TimeSpan.FromMinutes(5);

    public static RiskFlags Evaluate(RiskContext context)
    {
        var flags = RiskFlags.None;

        if (context.ClientTimeUtc.HasValue && (context.ClientTimeUtc.Value - context.ServerTimeUtc).Duration() > MaxClockSkew)
        {
            flags |= RiskFlags.ClockSkew;
        }

        if (!string.IsNullOrEmpty(context.PreviousDeviceRefHash) && !string.IsNullOrEmpty(context.DeviceRefHash)
            && !string.Equals(context.PreviousDeviceRefHash, context.DeviceRefHash, StringComparison.Ordinal))
        {
            flags |= RiskFlags.DeviceChanged;
        }

        if (context is { Position: not null, PreviousPosition: not null, PreviousEventUtc: not null })
        {
            var hours = (context.ServerTimeUtc - context.PreviousEventUtc.Value).TotalHours;
            var km = GeoCalculator.DistanceMeters(context.PreviousPosition.Value, context.Position.Value) / 1000d;
            // Ignore tiny movements (GPS jitter) and require a measurable interval.
            if (km > 1 && (hours <= 0 || km / hours > ImplausibleSpeedKmh))
            {
                flags |= RiskFlags.ImplausibleSpeed;
            }
        }

        return flags;
    }
}

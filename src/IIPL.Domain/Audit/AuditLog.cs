using IIPL.Domain.Common;

namespace IIPL.Domain.Audit;

/// <summary>Append-only audit trail entry.</summary>
public sealed class AuditLog : Entity<long>
{
    private AuditLog() { }

    public AuditLog(DateTime occurredAtUtc, int? userId, string? userName, string action, string? entityType, string? entityId,
        string? oldValues, string? newValues, string? ipAddress, string? userAgent, string? correlationId)
    {
        OccurredAtUtc = occurredAtUtc;
        UserId = userId;
        UserName = userName;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        OldValues = oldValues;
        NewValues = newValues;
        IpAddress = ipAddress;
        UserAgent = userAgent is { Length: > 512 } ua ? ua[..512] : userAgent;
        CorrelationId = correlationId;
    }

    public DateTime OccurredAtUtc { get; private set; }
    public int? UserId { get; private set; }
    public string? UserName { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string? EntityType { get; private set; }
    public string? EntityId { get; private set; }
    public string? OldValues { get; private set; }
    public string? NewValues { get; private set; }
    public string? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public string? CorrelationId { get; private set; }
}

using IIPL.Domain.Common;

namespace IIPL.Domain.Communication;

/// <summary>Append-only audit trail for communication monitoring inspections, attachment previews/downloads, and exports.</summary>
public sealed class CommunicationAuditLog : Entity<long>
{
    private CommunicationAuditLog() { }

    public CommunicationAuditLog(
        DateTime occurredAtUtc,
        int actorUserId,
        string actorUserName,
        string action,
        int? targetConversationId,
        long? targetMessageId,
        long? targetAttachmentId,
        string? detailsJson,
        string? ipAddress,
        string? userAgent,
        string? correlationId)
    {
        OccurredAtUtc = occurredAtUtc;
        ActorUserId = actorUserId;
        ActorUserName = Guard.Required(actorUserName, nameof(ActorUserName), 256);
        Action = Guard.Required(action, nameof(Action), 100);
        TargetConversationId = targetConversationId;
        TargetMessageId = targetMessageId;
        TargetAttachmentId = targetAttachmentId;
        DetailsJson = detailsJson is { Length: > 2000 } s ? s[..2000] : detailsJson;
        IpAddress = ipAddress is { Length: > 64 } ip ? ip[..64] : ipAddress;
        UserAgent = userAgent is { Length: > 512 } ua ? ua[..512] : userAgent;
        CorrelationId = correlationId is { Length: > 64 } c ? c[..64] : correlationId;
    }

    public DateTime OccurredAtUtc { get; private set; }
    public int ActorUserId { get; private set; }
    public string ActorUserName { get; private set; } = string.Empty;
    public string Action { get; private set; } = string.Empty;
    public int? TargetConversationId { get; private set; }
    public long? TargetMessageId { get; private set; }
    public long? TargetAttachmentId { get; private set; }
    public string? DetailsJson { get; private set; }
    public string? IpAddress { get; private set; }
    public string? UserAgent { get; private set; }
    public string? CorrelationId { get; private set; }
}

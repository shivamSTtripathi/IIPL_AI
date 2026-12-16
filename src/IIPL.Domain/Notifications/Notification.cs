using IIPL.Domain.Common;

namespace IIPL.Domain.Notifications;

public enum NotificationCategory
{
    Leave = 1,
    Holiday = 2,
    Birthday = 3,
}

/// <summary>
/// In-app notification. <see cref="RecipientUserId"/> null means a broadcast to every active user. <see cref="DedupeKey"/> is unique, so the
/// same event can never notify twice. Bodies must not contain confidential details such as leave reasons or attachment names.
/// </summary>
public sealed class Notification : Entity<long>
{
    private Notification() { }

    public Notification(int? recipientUserId, NotificationCategory category, string title, string body, string? linkUrl, string dedupeKey,
        DateTime createdAtUtc, DateTime? expiresAtUtc)
    {
        if (!Enum.IsDefined(category))
        {
            throw new DomainException("Unknown notification category.");
        }

        if (expiresAtUtc.HasValue && expiresAtUtc.Value <= createdAtUtc)
        {
            throw new DomainException("A notification must expire after it is created.");
        }

        RecipientUserId = recipientUserId;
        Category = category;
        Title = Guard.Required(title, nameof(Title), 150);
        Body = Guard.Required(body, nameof(Body), 500);
        LinkUrl = Guard.Optional(linkUrl, nameof(LinkUrl), 300);
        if (LinkUrl is not null && !LinkUrl.StartsWith('/'))
        {
            throw new DomainException("Notification links must be relative to the application.");
        }

        DedupeKey = Guard.Required(dedupeKey, nameof(DedupeKey), 150);
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public int? RecipientUserId { get; private set; }
    public NotificationCategory Category { get; private set; }
    public string Title { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public string? LinkUrl { get; private set; }
    public string DedupeKey { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime? ExpiresAtUtc { get; private set; }

    public bool IsBroadcast => RecipientUserId is null;
}

/// <summary>Read receipt per user (works for broadcasts, which have no single recipient).</summary>
public sealed class NotificationRead
{
    private NotificationRead() { }

    public NotificationRead(long notificationId, int userId, DateTime readAtUtc)
    {
        NotificationId = notificationId;
        UserId = userId;
        ReadAtUtc = readAtUtc;
    }

    public long NotificationId { get; private set; }
    public int UserId { get; private set; }
    public DateTime ReadAtUtc { get; private set; }
}

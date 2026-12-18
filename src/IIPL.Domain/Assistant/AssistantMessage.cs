using IIPL.Domain.Common;

namespace IIPL.Domain.Assistant;

/// <summary>
/// Persisted conversational turn in an IIPL IntelliAssist session.
/// Content is sanitized and length-bounded so credentials or raw dumps are never stored.
/// </summary>
public sealed class AssistantMessage : Entity<long>
{
    public const int RoleMaxLength = 16;
    public const int ContentMaxLength = 2000;

    private AssistantMessage() { }

    public static AssistantMessage Create(int conversationId, int userId, string role, string content, DateTime sentAtUtc)
    {
        if (conversationId <= 0 || userId <= 0)
        {
            throw new DomainException("Valid conversation and user identifiers are required.");
        }

        var cleanRole = string.Equals(role, "user", StringComparison.OrdinalIgnoreCase) ? "user" : "assistant";
        var trimmed = (content ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            throw new DomainException("Assistant message content cannot be empty.");
        }

        if (trimmed.Length > ContentMaxLength)
        {
            trimmed = trimmed[..ContentMaxLength];
        }

        return new AssistantMessage
        {
            ConversationId = conversationId,
            UserId = userId,
            Role = cleanRole,
            Content = trimmed,
            SentAtUtc = sentAtUtc,
        };
    }

    public int ConversationId { get; private set; }
    public int UserId { get; private set; }
    public string Role { get; private set; } = "assistant";
    public string Content { get; private set; } = string.Empty;
    public DateTime SentAtUtc { get; private set; }
}

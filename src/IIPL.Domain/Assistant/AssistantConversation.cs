using IIPL.Domain.Common;

namespace IIPL.Domain.Assistant;

/// <summary>
/// Per-user IIPL IntelliAssist conversation metadata with retention expiry.
/// Associated strictly with the authenticated Identity user ID.
/// </summary>
public sealed class AssistantConversation : AuditableEntity
{
    public const int KeyMaxLength = 64;
    public const int TitleMaxLength = 120;

    private AssistantConversation() { }

    public static AssistantConversation Create(int userId, string conversationKey, string? title, DateTime nowUtc, DateTime expiresAtUtc)
    {
        if (userId <= 0)
        {
            throw new DomainException("Valid authenticated user id is required.");
        }

        return new AssistantConversation
        {
            UserId = userId,
            ConversationKey = Guard.Required(conversationKey, nameof(ConversationKey), KeyMaxLength),
            Title = TrimTo(title, TitleMaxLength),
            LastActivityUtc = nowUtc,
            ExpiresAtUtc = expiresAtUtc,
        };
    }

    public int UserId { get; private set; }
    public string ConversationKey { get; private set; } = string.Empty;
    public string? Title { get; private set; }
    public DateTime LastActivityUtc { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }

    public void Touch(DateTime nowUtc, DateTime expiresAtUtc, string? titleIfMissing = null)
    {
        LastActivityUtc = nowUtc;
        ExpiresAtUtc = expiresAtUtc;
        if (string.IsNullOrWhiteSpace(Title) && !string.IsNullOrWhiteSpace(titleIfMissing))
        {
            Title = TrimTo(titleIfMissing, TitleMaxLength);
        }
    }

    private static string? TrimTo(string? value, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        return trimmed.Length <= maxLen ? trimmed : trimmed[..maxLen].TrimEnd();
    }
}

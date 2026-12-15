using IIPL.Domain.Common;

namespace IIPL.Domain.Communication;

/// <summary>Group-level posting, membership, and retention settings.</summary>
public sealed class ChatGroupSettings : Entity<int>, IAuditable
{
    private ChatGroupSettings() { }

    public ChatGroupSettings(int conversationId, bool onlyAdminsCanPost = false, bool onlyAdminsCanAddMembers = true, bool allowFileSharing = true, int? retentionDaysOverride = null)
    {
        ConversationId = conversationId;
        Update(onlyAdminsCanPost, onlyAdminsCanAddMembers, allowFileSharing, retentionDaysOverride);
    }

    public int ConversationId { get; private set; }
    public ChatConversation? Conversation { get; private set; }
    public bool OnlyAdminsCanPost { get; private set; }
    public bool OnlyAdminsCanAddMembers { get; private set; }
    public bool AllowFileSharing { get; private set; }
    public int? RetentionDaysOverride { get; private set; }

    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }

    public void Update(bool onlyAdminsCanPost, bool onlyAdminsCanAddMembers, bool allowFileSharing, int? retentionDaysOverride)
    {
        if (retentionDaysOverride is <= 0)
        {
            throw new DomainException("Retention days override must be positive.");
        }

        OnlyAdminsCanPost = onlyAdminsCanPost;
        OnlyAdminsCanAddMembers = onlyAdminsCanAddMembers;
        AllowFileSharing = allowFileSharing;
        RetentionDaysOverride = retentionDaysOverride;
    }
}

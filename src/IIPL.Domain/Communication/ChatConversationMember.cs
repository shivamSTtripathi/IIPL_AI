using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Communication;

/// <summary>Membership and per-user preferences/read state within a conversation.</summary>
public sealed class ChatConversationMember : AuditableEntity
{
    private ChatConversationMember() { }

    public ChatConversationMember(int conversationId, int employeeId, ConversationMemberRole role, DateTime joinedAtUtc)
    {
        if (employeeId <= 0)
        {
            throw new DomainException("Employee is required.");
        }

        if (!Enum.IsDefined(role))
        {
            throw new DomainException("Unknown member role.");
        }

        ConversationId = conversationId;
        EmployeeId = employeeId;
        Role = role;
        JoinedAtUtc = joinedAtUtc;
    }

    public int ConversationId { get; private set; }
    public ChatConversation? Conversation { get; private set; }
    public int EmployeeId { get; private set; }
    public Employee? Employee { get; private set; }
    public ConversationMemberRole Role { get; private set; }
    public DateTime JoinedAtUtc { get; private set; }
    public DateTime? LeftAtUtc { get; private set; }
    public bool IsPinned { get; private set; }
    public bool IsMuted { get; private set; }
    public long? LastReadMessageId { get; private set; }
    public DateTime? LastReadAtUtc { get; private set; }

    public bool IsActive => LeftAtUtc is null && !IsDeleted;

    public void ChangeRole(ConversationMemberRole role)
    {
        if (!Enum.IsDefined(role))
        {
            throw new DomainException("Unknown member role.");
        }

        Role = role;
    }

    public void SetPinned(bool isPinned) => IsPinned = isPinned;
    public void SetMuted(bool isMuted) => IsMuted = isMuted;

    public void MarkRead(long messageId, DateTime readAtUtc)
    {
        if (LastReadMessageId is null || messageId > LastReadMessageId.Value)
        {
            LastReadMessageId = messageId;
            LastReadAtUtc = readAtUtc;
        }
    }

    public void Leave(DateTime leftAtUtc)
    {
        LeftAtUtc ??= leftAtUtc;
    }

    public void Rejoin(ConversationMemberRole role, DateTime rejoinedAtUtc)
    {
        Role = role;
        LeftAtUtc = null;
        JoinedAtUtc = rejoinedAtUtc;
    }
}

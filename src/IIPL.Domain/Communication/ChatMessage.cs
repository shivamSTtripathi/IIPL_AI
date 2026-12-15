using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Communication;

/// <summary>A message within a conversation (text, attachment bundle, or system event).</summary>
public sealed class ChatMessage : Entity<long>, IAuditable, ISoftDeletable
{
    public const int BodyMaxLength = 4000;

    private ChatMessage() { }

    public ChatMessage(
        int conversationId,
        int senderEmployeeId,
        ChatMessageType messageType,
        string? body,
        long? replyToMessageId = null,
        long? forwardedFromMessageId = null)
    {
        if (senderEmployeeId <= 0)
        {
            throw new DomainException("Sender is required.");
        }

        if (!Enum.IsDefined(messageType))
        {
            throw new DomainException("Unknown message type.");
        }

        ConversationId = conversationId;
        SenderEmployeeId = senderEmployeeId;
        MessageType = messageType;
        Body = Guard.Optional(body, nameof(Body), BodyMaxLength) ?? string.Empty;
        ReplyToMessageId = replyToMessageId;
        ForwardedFromMessageId = forwardedFromMessageId;
    }

    public int ConversationId { get; private set; }
    public ChatConversation? Conversation { get; private set; }
    public int SenderEmployeeId { get; private set; }
    public Employee? SenderEmployee { get; private set; }
    public long? ReplyToMessageId { get; private set; }
    public ChatMessage? ReplyToMessage { get; private set; }
    public long? ForwardedFromMessageId { get; private set; }
    public ChatMessage? ForwardedFromMessage { get; private set; }
    public ChatMessageType MessageType { get; private set; }
    public string Body { get; private set; } = string.Empty;
    public bool IsEdited { get; private set; }
    public DateTime? EditedAtUtc { get; private set; }
    public bool IsFlagged { get; private set; }

    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }

    public void Edit(string newBody, DateTime editedAtUtc)
    {
        if (MessageType == ChatMessageType.System)
        {
            throw new DomainException("System messages cannot be edited.");
        }

        Body = Guard.Required(newBody, nameof(Body), BodyMaxLength);
        IsEdited = true;
        EditedAtUtc = editedAtUtc;
    }

    public void MarkFlagged(bool isFlagged) => IsFlagged = isFlagged;
}

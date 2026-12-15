using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Communication;

/// <summary>Per-message delivery and read receipt per employee.</summary>
public sealed class ChatMessageReadReceipt : Entity<long>
{
    private ChatMessageReadReceipt() { }

    public ChatMessageReadReceipt(int conversationId, long messageId, int employeeId, DateTime deliveredAtUtc, DateTime? readAtUtc = null)
    {
        ConversationId = conversationId;
        MessageId = messageId;
        EmployeeId = employeeId;
        DeliveredAtUtc = deliveredAtUtc;
        ReadAtUtc = readAtUtc;
    }

    public int ConversationId { get; private set; }
    public ChatConversation? Conversation { get; private set; }
    public long MessageId { get; private set; }
    public ChatMessage? Message { get; private set; }
    public int EmployeeId { get; private set; }
    public Employee? Employee { get; private set; }
    public DateTime DeliveredAtUtc { get; private set; }
    public DateTime? ReadAtUtc { get; private set; }

    public void MarkRead(DateTime readAtUtc)
    {
        ReadAtUtc ??= readAtUtc;
    }
}

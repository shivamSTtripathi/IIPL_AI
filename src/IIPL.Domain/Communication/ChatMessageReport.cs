using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Communication;

/// <summary>Employee-submitted report flagging a message for compliance/HR review.</summary>
public sealed class ChatMessageReport : Entity<int>, IAuditable
{
    private ChatMessageReport() { }

    public ChatMessageReport(long messageId, int conversationId, int reportedByEmployeeId, string reason)
    {
        MessageId = messageId;
        ConversationId = conversationId;
        ReportedByEmployeeId = reportedByEmployeeId;
        Reason = Guard.Required(reason, nameof(Reason), 1000);
        Status = MessageReportStatus.Open;
    }

    public long MessageId { get; private set; }
    public ChatMessage? Message { get; private set; }
    public int ConversationId { get; private set; }
    public ChatConversation? Conversation { get; private set; }
    public int ReportedByEmployeeId { get; private set; }
    public Employee? ReportedByEmployee { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public MessageReportStatus Status { get; private set; }
    public int? ReviewedByUserId { get; private set; }
    public DateTime? ReviewedAtUtc { get; private set; }
    public string? ReviewNotes { get; private set; }

    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }

    public void Review(int reviewerUserId, MessageReportStatus status, string? notes, DateTime reviewedAtUtc)
    {
        if (status == MessageReportStatus.Open)
        {
            throw new DomainException("Select Reviewed or Dismissed.");
        }

        Status = status;
        ReviewedByUserId = reviewerUserId;
        ReviewedAtUtc = reviewedAtUtc;
        ReviewNotes = Guard.Optional(notes, nameof(ReviewNotes), 1000);
    }
}

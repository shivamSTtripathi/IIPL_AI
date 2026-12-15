using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Communication;

/// <summary>Emoji reaction by an employee on a message.</summary>
public sealed class ChatMessageReaction : Entity<long>
{
    private ChatMessageReaction() { }

    public ChatMessageReaction(long messageId, int employeeId, string emoji, DateTime createdAtUtc)
    {
        MessageId = messageId;
        EmployeeId = employeeId;
        Emoji = Guard.Required(emoji, nameof(Emoji), 32);
        CreatedAtUtc = createdAtUtc;
    }

    public long MessageId { get; private set; }
    public ChatMessage? Message { get; private set; }
    public int EmployeeId { get; private set; }
    public Employee? Employee { get; private set; }
    public string Emoji { get; private set; } = string.Empty;
    public DateTime CreatedAtUtc { get; private set; }
}

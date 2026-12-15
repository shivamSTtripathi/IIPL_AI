using System.Globalization;
using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Communication;

/// <summary>One-to-one or group conversation inside IIPL Teams.</summary>
public sealed class ChatConversation : AuditableEntity
{
    public const int TitleMaxLength = 150;
    public const int DescriptionMaxLength = 500;
    public const int PreviewMaxLength = 250;

    private ChatConversation() { }

    public static ChatConversation CreateDirect(int employeeAId, int employeeBId)
    {
        if (employeeAId <= 0 || employeeBId <= 0)
        {
            throw new DomainException("Valid employees are required to start a conversation.");
        }

        if (employeeAId == employeeBId)
        {
            throw new DomainException("Cannot start a direct conversation with yourself.");
        }

        return new ChatConversation
        {
            Type = ConversationType.Direct,
            DirectKey = BuildDirectKey(employeeAId, employeeBId),
            CreatedByEmployeeId = employeeAId,
        };
    }

    public static ChatConversation CreateGroup(int createdByEmployeeId, string title, string? description)
    {
        if (createdByEmployeeId <= 0)
        {
            throw new DomainException("Group creator is required.");
        }

        return new ChatConversation
        {
            Type = ConversationType.Group,
            Title = Guard.Required(title, nameof(Title), TitleMaxLength),
            Description = Guard.Optional(description, nameof(Description), DescriptionMaxLength),
            CreatedByEmployeeId = createdByEmployeeId,
        };
    }

    public static string BuildDirectKey(int employeeAId, int employeeBId)
    {
        var min = Math.Min(employeeAId, employeeBId);
        var max = Math.Max(employeeAId, employeeBId);
        return string.Create(CultureInfo.InvariantCulture, $"{min}:{max}");
    }

    public ConversationType Type { get; private set; }
    public string? DirectKey { get; private set; }
    public string? Title { get; private set; }
    public string? Description { get; private set; }
    public int CreatedByEmployeeId { get; private set; }
    public Employee? CreatedByEmployee { get; private set; }
    public long? LastMessageId { get; private set; }
    public DateTime? LastMessageAtUtc { get; private set; }
    public string? LastMessagePreview { get; private set; }
    public bool IsArchived { get; private set; }

    public void UpdateGroupDetails(string title, string? description)
    {
        if (Type != ConversationType.Group)
        {
            throw new DomainException("Only group conversations have a title and description.");
        }

        Title = Guard.Required(title, nameof(Title), TitleMaxLength);
        Description = Guard.Optional(description, nameof(Description), DescriptionMaxLength);
    }

    public void RecordLastMessage(long messageId, DateTime sentAtUtc, string? preview)
    {
        LastMessageId = messageId;
        LastMessageAtUtc = sentAtUtc;
        LastMessagePreview = preview is { Length: > PreviewMaxLength }
            ? preview[..(PreviewMaxLength - 1)] + "…"
            : preview;
    }

    public void Archive() => IsArchived = true;
}

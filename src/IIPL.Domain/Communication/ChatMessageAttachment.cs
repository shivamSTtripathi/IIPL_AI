using IIPL.Domain.Common;
using IIPL.Domain.Organization;

namespace IIPL.Domain.Communication;

/// <summary>Metadata for a file attached to a chat message. Files are stored outside wwwroot under an opaque key.</summary>
public sealed class ChatMessageAttachment : Entity<long>, ISoftDeletable
{
    public const int FileNameMaxLength = 255;
    public const int ContentTypeMaxLength = 150;

    private ChatMessageAttachment() { }

    public ChatMessageAttachment(
        long messageId,
        int conversationId,
        int uploadedByEmployeeId,
        string storageKey,
        string originalFileName,
        string contentType,
        string fileExtension,
        long fileSizeBytes,
        string sha256Hash,
        AttachmentScanStatus scanStatus,
        DateTime createdAtUtc)
    {
        if (fileSizeBytes <= 0)
        {
            throw new DomainException("Attachment must not be empty.");
        }

        MessageId = messageId;
        ConversationId = conversationId;
        UploadedByEmployeeId = uploadedByEmployeeId;
        StorageKey = Guard.Required(storageKey, nameof(StorageKey), 120);
        OriginalFileName = Guard.Required(originalFileName, nameof(OriginalFileName), FileNameMaxLength);
        ContentType = Guard.Required(contentType, nameof(ContentType), ContentTypeMaxLength);
        FileExtension = Guard.Required(fileExtension, nameof(FileExtension), 20).ToLowerInvariant();
        FileSizeBytes = fileSizeBytes;
        Sha256Hash = Guard.Required(sha256Hash, nameof(Sha256Hash), 64);
        ScanStatus = scanStatus;
        CreatedAtUtc = createdAtUtc;
    }

    public long MessageId { get; private set; }
    public ChatMessage? Message { get; private set; }
    public int ConversationId { get; private set; }
    public ChatConversation? Conversation { get; private set; }
    public int UploadedByEmployeeId { get; private set; }
    public Employee? UploadedByEmployee { get; private set; }
    public string StorageKey { get; private set; } = string.Empty;
    public string OriginalFileName { get; private set; } = string.Empty;
    public string ContentType { get; private set; } = string.Empty;
    public string FileExtension { get; private set; } = string.Empty;
    public long FileSizeBytes { get; private set; }
    public string Sha256Hash { get; private set; } = string.Empty;
    public AttachmentScanStatus ScanStatus { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }

    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }
}

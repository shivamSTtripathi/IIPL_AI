using IIPL.Domain.Communication;

namespace IIPL.Application.Communication;

public sealed record StoredChatFile(string StorageKey, string Sha256Hash, long SizeBytes);

public interface IChatFileStorage
{
    Task<StoredChatFile> SaveAsync(string originalFileName, Stream content, CancellationToken cancellationToken = default);
    Task<Stream?> OpenReadAsync(string storageKey, CancellationToken cancellationToken = default);
    Task DeleteIfExistsAsync(string storageKey, CancellationToken cancellationToken = default);
}

public interface IMalwareScanner
{
    Task<AttachmentScanStatus> ScanAsync(Stream content, string fileName, string contentType, CancellationToken cancellationToken = default);
}

public interface IChatRealtimePublisher
{
    Task PublishMessageSentAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, ChatMessageDto message, CancellationToken cancellationToken = default);
    Task PublishMessageUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, ChatMessageDto message, CancellationToken cancellationToken = default);
    Task PublishMessageDeletedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, long messageId, CancellationToken cancellationToken = default);
    Task PublishReactionsUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, long messageId, IReadOnlyList<ChatReactionDto> reactions, CancellationToken cancellationToken = default);
    Task PublishReadReceiptAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, int readerEmployeeId, long lastReadMessageId, DateTime readAtUtc, CancellationToken cancellationToken = default);
    Task PublishConversationUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, string eventType, CancellationToken cancellationToken = default);
    Task PublishPresenceChangedAsync(int employeeId, PresenceStatus status, DateTime lastSeenAtUtc, CancellationToken cancellationToken = default);
}

using IIPL.Application.Communication;
using IIPL.Domain.Communication;

namespace IIPL.Infrastructure.Communication;

public sealed class NullChatRealtimePublisher : IChatRealtimePublisher
{
    public Task PublishMessageSentAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, ChatMessageDto message, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task PublishMessageUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, ChatMessageDto message, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task PublishMessageDeletedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, long messageId, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task PublishReactionsUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, long messageId, IReadOnlyList<ChatReactionDto> reactions, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task PublishReadReceiptAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, int readerEmployeeId, long lastReadMessageId, DateTime readAtUtc, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task PublishConversationUpdatedAsync(int conversationId, IReadOnlyList<int> memberEmployeeIds, string eventType, CancellationToken cancellationToken = default) => Task.CompletedTask;
    public Task PublishPresenceChangedAsync(int employeeId, PresenceStatus status, DateTime lastSeenAtUtc, CancellationToken cancellationToken = default) => Task.CompletedTask;
}

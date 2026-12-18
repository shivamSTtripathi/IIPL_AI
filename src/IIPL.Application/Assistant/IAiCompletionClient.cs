using IIPL.Shared.Results;

namespace IIPL.Application.Assistant;

public sealed record AiToolCall(string Id, string Name, string ArgumentsJson, string? ExtraContentJson = null);

public sealed record AiChatMessage(
    string Role,
    string? Content,
    string? ToolCallId = null,
    IReadOnlyList<AiToolCall>? ToolCalls = null);

public sealed record AiToolDefinition(string Name, string Description, object ParametersSchema);

public sealed record AiCompletionRequest(
    IReadOnlyList<AiChatMessage> Messages,
    IReadOnlyList<AiToolDefinition>? Tools = null);

public sealed record AiCompletionResponse(
    string? Content,
    IReadOnlyList<AiToolCall> ToolCalls,
    string? ModelUsed);

/// <summary>Server-side AI completion provider abstraction (implemented in IIPL.Infrastructure).</summary>
public interface IAiCompletionClient
{
    bool IsConfigured { get; }
    string ProviderName { get; }
    Task<Result<AiCompletionResponse>> CompleteAsync(AiCompletionRequest request, CancellationToken cancellationToken = default);
}

/// <summary>Per-user conversation context store so users can never access another user's chat history.</summary>
public interface IAssistantConversationStore
{
    Task<IReadOnlyList<AssistantTurnDto>> GetTurnsAsync(int userId, string conversationId, CancellationToken cancellationToken = default);
    Task<string?> GetLatestConversationIdAsync(int userId, CancellationToken cancellationToken = default);
    Task SaveTurnAsync(int userId, string conversationId, AssistantTurnDto userTurn, AssistantTurnDto assistantTurn, int maxTurns, CancellationToken cancellationToken = default);
    Task ClearAsync(int userId, string? conversationId, CancellationToken cancellationToken = default);
}

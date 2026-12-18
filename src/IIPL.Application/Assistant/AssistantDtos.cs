namespace IIPL.Application.Assistant;

public sealed record AssistantChatRequest(string? ConversationId, string Message);

public sealed record AssistantTurnDto(
    string Role,
    string Content,
    DateTime TimestampUtc,
    string TimestampIst);

public sealed record AssistantChatResponse(
    string ConversationId,
    string Reply,
    string Intent,
    string RoleLabel,
    DateTime TimestampUtc,
    string TimestampIst,
    bool UsedFallback,
    IReadOnlyList<string> SuggestedPrompts);

public sealed record AssistantBootstrapDto(
    string DisplayName,
    string RoleLabel,
    bool HasEmployeeProfile,
    bool AiProviderConfigured,
    string ProviderName,
    IReadOnlyList<string> SuggestedPrompts,
    string? ActiveConversationId,
    IReadOnlyList<AssistantTurnDto> Messages);

public sealed record AssistantIntentResult(
    string Intent,
    double Confidence,
    bool NeedsClarification,
    string? ClarificationQuestion,
    string? RequiredPermissionGroup);

using IIPL.Application.Abstractions;
using IIPL.Application.Assistant;
using IIPL.Application.Authorization;
using IIPL.Shared.Results;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace IIPL.UnitTests.Assistant;

public sealed class ChatbotServiceTests
{
    [Fact]
    public void Intent_parser_classifies_queries_clarifications_and_followups()
    {
        Assert.Equal(AssistantIntentParser.Intents.AttendanceToday, AssistantIntentParser.Classify("What are my attendance hours today?").Intent);
        Assert.Equal(AssistantIntentParser.Intents.LeaveBalance, AssistantIntentParser.Classify("How many leaves do I have remaining?").Intent);
        Assert.Equal(AssistantIntentParser.Intents.MyProjects, AssistantIntentParser.Classify("Show my assigned projects.").Intent);
        Assert.Equal(AssistantIntentParser.Intents.MyTasks, AssistantIntentParser.Classify("What tasks are pending?").Intent);
        Assert.Equal(AssistantIntentParser.Intents.PendingLeaves, AssistantIntentParser.Classify("Show pending leave applications.").Intent);
        Assert.Equal(AssistantIntentParser.Intents.TeamAttendance, AssistantIntentParser.Classify("Show my team's attendance.").Intent);
        Assert.Equal(AssistantIntentParser.Intents.OrgAttendanceToday, AssistantIntentParser.Classify("Show today's overall attendance.").Intent);
        Assert.Equal(AssistantIntentParser.Intents.OrgAttendanceMonthly, AssistantIntentParser.Classify("Give me the monthly attendance summary.").Intent);
        Assert.Equal(AssistantIntentParser.Intents.DepartmentAttendance, AssistantIntentParser.Classify("Give me the department-wise attendance summary.").Intent);
        Assert.Equal(AssistantIntentParser.Intents.MissingAttendance, AssistantIntentParser.Classify("Find employees with missing attendance.").Intent);
        Assert.Equal(AssistantIntentParser.Intents.OverallProjectProgress, AssistantIntentParser.Classify("Give me the overall project progress.").Intent);
        Assert.Equal(AssistantIntentParser.Intents.DelayedAssignments, AssistantIntentParser.Classify("Which assignments are delayed?").Intent);
        Assert.Equal(AssistantIntentParser.Intents.WorkforceStats, AssistantIntentParser.Classify("Show department-wise workforce statistics.").Intent);
        Assert.Equal("Rohan", AssistantIntentParser.ExtractSearchTarget("Show attendance for Rohan?"));

        var ambiguous = AssistantIntentParser.Classify("leave");
        Assert.True(ambiguous.NeedsClarification);
        Assert.NotNull(ambiguous.ClarificationQuestion);

        var history = new List<AssistantTurnDto>
        {
            new("user", "Show my attendance today.", DateTime.UtcNow, "03:00 PM IST"),
            new("assistant", "Checked in at 09:30 AM.", DateTime.UtcNow, "03:00 PM IST"),
        };
        Assert.Equal(AssistantIntentParser.Intents.AttendanceYesterday, AssistantIntentParser.Classify("What about yesterday?", history).Intent);

        var leaveHistory = new List<AssistantTurnDto>
        {
            new("user", "Show my leave balance.", DateTime.UtcNow, "03:00 PM IST"),
        };
        Assert.Equal(AssistantIntentParser.Intents.Holidays, AssistantIntentParser.Classify("What about holidays?", leaveHistory).Intent);
        Assert.Equal(AssistantIntentParser.Intents.LeaveRequests, AssistantIntentParser.Classify("What about pending?", leaveHistory).Intent);

        var empLookupHistory = new List<AssistantTurnDto>
        {
            new("user", "Show attendance for Rohan", DateTime.UtcNow, "03:00 PM IST"),
        };
        Assert.Equal(AssistantIntentParser.Intents.EmployeeAttendanceLookup, AssistantIntentParser.Classify("What about Priya?", empLookupHistory).Intent);
        Assert.Equal("Priya", AssistantIntentParser.ExtractSearchTarget("What about Priya?"));

        var projHistory = new List<AssistantTurnDto>
        {
            new("user", "Show my tasks.", DateTime.UtcNow, "03:00 PM IST"),
        };
        Assert.Equal(AssistantIntentParser.Intents.MyTaskDependencies, AssistantIntentParser.Classify("What blocks them?", projHistory).Intent);
    }

    [Fact]
    public async Task Unauthenticated_user_is_rejected()
    {
        var sut = CreateSut(new StubCurrentUser(false, null, null), new HashSet<string>(), new StubAiClient(false, null));
        var res = await sut.AskAsync(new AssistantChatRequest(null, "What is my attendance today?"));
        Assert.True(res.IsFailure);
        Assert.Equal("Auth.NotAuthenticated", res.Error.Code);
    }

    [Fact]
    public async Task Unauthorized_employee_never_triggers_ai_and_gets_polite_denial()
    {
        var ai = new StubAiClient(true, "Should not be called");
        var perms = new HashSet<string>(StringComparer.Ordinal) { Permissions.Attendance.Mark, Permissions.Leave.Apply };
        var sut = CreateSut(new StubCurrentUser(true, 10, 101), perms, ai);

        var res = await sut.AskAsync(new AssistantChatRequest(null, "Show pending leave applications."));
        Assert.True(res.IsSuccess);
        Assert.Equal(ChatbotService.UnauthorizedReply, res.Value.Reply);
        Assert.Equal(0, ai.Calls);
    }

    [Fact]
    public async Task Configured_ai_provider_returns_reply_and_isolates_history_per_user()
    {
        var store = new InTestConversationStore();
        var ai = new StubAiClient(true, "I can help with that once live data is connected.");
        var perms = new HashSet<string>(StringComparer.Ordinal) { Permissions.Attendance.Mark, Permissions.Leave.Apply };

        var user1 = CreateSut(new StubCurrentUser(true, 10, 101), perms, ai, store);
        var reply = await user1.AskAsync(new AssistantChatRequest("conv-1", "What is my attendance today?"));
        Assert.True(reply.IsSuccess);
        Assert.False(reply.Value.UsedFallback);
        Assert.Equal("conv-1", reply.Value.ConversationId);

        // A second user cannot read user1's conversationId.
        var user2 = CreateSut(new StubCurrentUser(true, 20, 202), perms, ai, store);
        var otherHistory = await user2.GetHistoryAsync("conv-1");
        Assert.True(otherHistory.IsSuccess);
        Assert.Empty(otherHistory.Value);

        await user1.ClearHistoryAsync("conv-1");
        var cleared = await user1.GetHistoryAsync("conv-1");
        Assert.True(cleared.IsSuccess);
        Assert.Empty(cleared.Value);
    }

    [Fact]
    public async Task Provider_failure_falls_back_gracefully_without_throwing()
    {
        var ai = new StubAiClient(true, null, Error.Validation("Assistant.Timeout", "Timed out"));
        var perms = new HashSet<string>(StringComparer.Ordinal) { Permissions.Attendance.Mark, Permissions.Leave.Apply };
        var sut = CreateSut(new StubCurrentUser(true, 10, 101), perms, ai);

        var res = await sut.AskAsync(new AssistantChatRequest(null, "How can I apply for leave?"));
        Assert.True(res.IsSuccess);
        Assert.True(res.Value.UsedFallback);
        Assert.Contains("/Leave/Apply", res.Value.Reply, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Tool_call_from_ai_executes_tool_and_formats_response()
    {
        var ai = new ToolCallingStubAiClient();
        var perms = new HashSet<string>(StringComparer.Ordinal) { Permissions.Attendance.Mark };
        var sut = CreateSut(new StubCurrentUser(true, 10, 101), perms, ai, toolExecutor: new StubToolExecutor("{\"worked\":\"4h 15m\"}", "Worked 4h 15m"));

        var res = await sut.AskAsync(new AssistantChatRequest(null, "How many hours today?"));
        Assert.True(res.IsSuccess);
        Assert.False(res.Value.UsedFallback);
        Assert.Equal("Based on your record, you have worked 4h 15m today.", res.Value.Reply);
        Assert.Equal(2, ai.Calls);
    }

    [Fact]
    public async Task Duplicate_requests_within_window_reuse_cached_response_and_sanitize_secrets()
    {
        var ai = new StubAiClient(true, "Response with secret token Bearer abcdefghij123456.");
        var store = new InTestConversationStore();
        var perms = new HashSet<string>(StringComparer.Ordinal) { Permissions.Attendance.Mark };
        var sut = CreateSut(new StubCurrentUser(true, 10, 101), perms, ai, store);

        var first = await sut.AskAsync(new AssistantChatRequest("conv-dup", "Tell me about attendance status?"));
        var second = await sut.AskAsync(new AssistantChatRequest("conv-dup", "Tell me about attendance status?"));

        Assert.True(first.IsSuccess);
        Assert.True(second.IsSuccess);
        Assert.Equal(1, ai.Calls);
        Assert.Equal(first.Value.Reply, second.Value.Reply);

        var saved = await store.GetTurnsAsync(10, "conv-dup");
        Assert.Equal(2, saved.Count);
        Assert.DoesNotContain("abcdefghij123456", saved[1].Content, StringComparison.Ordinal);
        Assert.Contains("[REDACTED]", saved[1].Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ai_prompt_caps_history_character_budget()
    {
        var ai = new InspectingAiClient();
        var store = new InTestConversationStore();
        var perms = new HashSet<string>(StringComparer.Ordinal) { Permissions.Attendance.Mark };
        var opts = new IntelliAssistOptions { MaxHistoryTurns = 10, MaxHistoryCharsForAi = 1200, DuplicateWindowSeconds = 0 };
        var sut = CreateSut(new StubCurrentUser(true, 10, 101), perms, ai, store, opts: opts);

        for (var i = 0; i < 6; i++)
        {
            await store.SaveTurnAsync(10, "conv-cap",
                new AssistantTurnDto("user", $"Question {i}", DateTime.UtcNow, "03:00 PM IST"),
                new AssistantTurnDto("assistant", new string('x', 800), DateTime.UtcNow, "03:00 PM IST"),
                10);
        }

        var res = await sut.AskAsync(new AssistantChatRequest("conv-cap", "How many hours worked so far?"));
        Assert.True(res.IsSuccess);
        Assert.NotNull(ai.LastRequest);
        var historyChars = ai.LastRequest!.Messages.Skip(1).SkipLast(1).Sum(m => m.Content?.Length ?? 0);
        Assert.True(historyChars <= 1200);
    }

    private static ChatbotService CreateSut(
        ICurrentUser currentUser,
        IReadOnlySet<string> permissions,
        IAiCompletionClient ai,
        IAssistantConversationStore? store = null,
        IAssistantToolExecutor? toolExecutor = null,
        IntelliAssistOptions? opts = null) =>
        new(
            currentUser,
            new StubPermissionService(permissions),
            ai,
            store ?? new InTestConversationStore(),
            toolExecutor ?? new StubToolExecutor("{}", "Fallback"),
            new StubAuditService(),
            new MemoryCache(new MemoryCacheOptions()),
            TimeProvider.System,
            Options.Create(opts ?? new IntelliAssistOptions()),
            NullLogger<ChatbotService>.Instance);

    private sealed class StubCurrentUser(bool isAuth, int? userId, int? employeeId) : ICurrentUser
    {
        public bool IsAuthenticated => isAuth;
        public int? UserId => userId;
        public int? EmployeeId => employeeId;
        public string? UserName => isAuth ? "Test User" : null;
        public string? IpAddress => "127.0.0.1";
        public string? UserAgent => "UnitTest";
        public string? CorrelationId => "corr-1";
    }

    private sealed class StubPermissionService(IReadOnlySet<string> perms) : IPermissionService
    {
        public Task<IReadOnlySet<string>> GetPermissionsAsync(int userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(perms);

        public Task<bool> HasPermissionAsync(int userId, string permission, CancellationToken cancellationToken = default) =>
            Task.FromResult(perms.Contains(permission));

        public void InvalidateCache() { }
    }

    private sealed class StubAiClient(bool configured, string? reply, Error? error = null) : IAiCompletionClient
    {
        public int Calls { get; private set; }
        public bool IsConfigured => configured;
        public string ProviderName => "Gemini";

        public Task<Result<AiCompletionResponse>> CompleteAsync(AiCompletionRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            Result<AiCompletionResponse> result = error is not null
                ? error
                : new AiCompletionResponse(reply, [], "gemini-2.5-flash");
            return Task.FromResult(result);
        }
    }

    private sealed class StubToolExecutor(string json, string formatted) : IAssistantToolExecutor
    {
        public IReadOnlyList<AiToolDefinition> GetAuthorizedTools(IReadOnlySet<string> permissions, bool hasEmployeeProfile) =>
            [new AiToolDefinition("get_my_attendance_today", "Today attendance", new { type = "object" })];

        public Task<AssistantToolOutcome> ExecuteToolAsync(string toolName, string argumentsJson, IReadOnlySet<string> permissions, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AssistantToolOutcome(true, json, formatted));

        public Task<AssistantToolOutcome?> TryExecuteIntentAsync(string intent, string userMessage, IReadOnlySet<string> permissions, CancellationToken cancellationToken = default) =>
            Task.FromResult<AssistantToolOutcome?>(null);
    }

    private sealed class ToolCallingStubAiClient : IAiCompletionClient
    {
        public int Calls { get; private set; }
        public bool IsConfigured => true;
        public string ProviderName => "Gemini";

        public Task<Result<AiCompletionResponse>> CompleteAsync(AiCompletionRequest request, CancellationToken cancellationToken = default)
        {
            Calls++;
            Result<AiCompletionResponse> result = Calls == 1
                ? new AiCompletionResponse(null, [new AiToolCall("tc-1", "get_my_attendance_today", "{}")], "gemini-2.5-flash")
                : new AiCompletionResponse("Based on your record, you have worked 4h 15m today.", [], "gemini-2.5-flash");
            return Task.FromResult(result);
        }
    }

    private sealed class StubAuditService : IAuditService
    {
        public void Add(string action, string? entityType = null, string? entityId = null, object? oldValues = null, object? newValues = null) { }

        public Task WriteAsync(string action, string? entityType = null, string? entityId = null, object? oldValues = null, object? newValues = null,
            int? userId = null, string? userName = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }

    private sealed class InspectingAiClient : IAiCompletionClient
    {
        public AiCompletionRequest? LastRequest { get; private set; }
        public bool IsConfigured => true;
        public string ProviderName => "Gemini";

        public Task<Result<AiCompletionResponse>> CompleteAsync(AiCompletionRequest request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            return Task.FromResult(Result.Success(new AiCompletionResponse("Checked.", [], "gemini-2.5-flash")));
        }
    }

    private sealed class InTestConversationStore : IAssistantConversationStore
    {
        private readonly Dictionary<(int, string), List<AssistantTurnDto>> _store = [];
        private readonly Dictionary<int, string> _latest = [];

        public Task<IReadOnlyList<AssistantTurnDto>> GetTurnsAsync(int userId, string conversationId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AssistantTurnDto>>(_store.TryGetValue((userId, conversationId), out var list) ? [.. list] : []);

        public Task<string?> GetLatestConversationIdAsync(int userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_latest.GetValueOrDefault(userId));

        public Task SaveTurnAsync(int userId, string conversationId, AssistantTurnDto userTurn, AssistantTurnDto assistantTurn, int maxTurns,
            CancellationToken cancellationToken = default)
        {
            if (!_store.TryGetValue((userId, conversationId), out var list))
            {
                list = [];
                _store[(userId, conversationId)] = list;
            }
            list.Add(userTurn);
            list.Add(assistantTurn);
            _latest[userId] = conversationId;
            return Task.CompletedTask;
        }

        public Task ClearAsync(int userId, string? conversationId, CancellationToken cancellationToken = default)
        {
            if (conversationId is not null)
            {
                _store.Remove((userId, conversationId));
            }
            _latest.Remove(userId);
            return Task.CompletedTask;
        }
    }
}

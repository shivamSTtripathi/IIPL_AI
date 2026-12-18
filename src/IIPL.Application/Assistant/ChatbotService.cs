using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Common;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace IIPL.Application.Assistant;

public interface IChatbotService
{
    Task<Result<AssistantBootstrapDto>> GetBootstrapAsync(CancellationToken cancellationToken = default);
    Task<Result<AssistantChatResponse>> AskAsync(AssistantChatRequest request, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<AssistantTurnDto>>> GetHistoryAsync(string conversationId, CancellationToken cancellationToken = default);
    Task<Result> ClearHistoryAsync(string? conversationId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Orchestrates IIPL IntelliAssist: authenticates caller from server principal, enforces permissions,
/// maintains bounded per-user context, calls the configured AI provider with resilient fallback, and audits usage.
/// </summary>
public sealed partial class ChatbotService(
    ICurrentUser currentUser,
    IPermissionService permissionService,
    IAiCompletionClient aiClient,
    IAssistantConversationStore conversationStore,
    IAssistantToolExecutor toolExecutor,
    IAuditService audit,
    IMemoryCache cache,
    TimeProvider clock,
    IOptions<IntelliAssistOptions> options,
    ILogger<ChatbotService> logger) : IChatbotService
{
    public const string UnauthorizedReply = "Sorry, you don't have permission to access this information.";
    private static readonly ConcurrentDictionary<string, byte> InFlightRequests = new(StringComparer.Ordinal);

    public async Task<Result<AssistantBootstrapDto>> GetBootstrapAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId || !currentUser.IsAuthenticated)
        {
            return CommonErrors.NotAuthenticated;
        }

        var perms = await permissionService.GetPermissionsAsync(userId, cancellationToken);
        var roleLabel = ResolveRoleLabel(perms);
        var prompts = BuildSuggestedPrompts(perms, currentUser.EmployeeId.HasValue);
        var activeId = await conversationStore.GetLatestConversationIdAsync(userId, cancellationToken);
        var messages = activeId is not null
            ? await conversationStore.GetTurnsAsync(userId, activeId, cancellationToken)
            : [];

        return new AssistantBootstrapDto(
            currentUser.UserName ?? "User",
            roleLabel,
            currentUser.EmployeeId.HasValue,
            aiClient.IsConfigured,
            aiClient.ProviderName,
            prompts,
            activeId,
            messages);
    }

    public async Task<Result<AssistantChatResponse>> AskAsync(AssistantChatRequest request, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId || !currentUser.IsAuthenticated)
        {
            return CommonErrors.NotAuthenticated;
        }

        var opts = options.Value;
        if (!opts.Enabled)
        {
            return Error.Conflict("Assistant.Disabled", "IIPL IntelliAssist is currently disabled.");
        }

        var message = (request.Message ?? string.Empty).Trim();
        var maxLen = Math.Clamp(opts.MaxMessageLength, 100, 4000);
        if (message.Length == 0)
        {
            return Error.Validation("Assistant.EmptyMessage", "Please enter a question.");
        }

        if (message.Length > maxLen)
        {
            return Error.Validation("Assistant.MessageTooLong", $"Your message cannot exceed {maxLen} characters.");
        }

        var conversationId = NormalizeConversationId(request.ConversationId);
        var dupKey = BuildDuplicateKey(userId, conversationId, message);
        var dupWindow = Math.Clamp(opts.DuplicateWindowSeconds, 0, 30);
        if (dupWindow > 0 && cache.TryGetValue(dupKey, out AssistantChatResponse? cachedResponse) && cachedResponse is not null)
        {
            return cachedResponse;
        }

        if (!InFlightRequests.TryAdd(dupKey, 0))
        {
            return Error.Conflict("Assistant.DuplicateRequest", "This request is already being processed. Please wait a moment.");
        }

        try
        {
            var perms = await permissionService.GetPermissionsAsync(userId, cancellationToken);
            var roleLabel = ResolveRoleLabel(perms);
            var prompts = BuildSuggestedPrompts(perms, currentUser.EmployeeId.HasValue);
            var history = await conversationStore.GetTurnsAsync(userId, conversationId, cancellationToken);

            var intent = AssistantIntentParser.Classify(message, history);
            var nowUtc = clock.GetUtcNow().UtcDateTime;
            var nowIst = FormatIst(nowUtc);

            // Enforce server-side authorization before calling any AI provider or data service.
            if (!IsAuthorizedForIntent(intent.RequiredPermissionGroup, perms, currentUser.EmployeeId.HasValue))
            {
                await audit.WriteAsync("Assistant.AccessDenied", "Assistant", intent.Intent,
                    newValues: new { intent.Intent, RoleLabel = roleLabel }, cancellationToken: cancellationToken);

                var deniedTurn = new AssistantTurnDto("assistant", UnauthorizedReply, nowUtc, nowIst);
                var userTurn = new AssistantTurnDto("user", SanitizeForStorage(message), nowUtc, nowIst);
                await conversationStore.SaveTurnAsync(userId, conversationId, userTurn, deniedTurn, opts.MaxHistoryTurns, cancellationToken);

                return new AssistantChatResponse(conversationId, UnauthorizedReply, intent.Intent, roleLabel, nowUtc, nowIst, UsedFallback: true, prompts);
            }

            string reply;
            bool usedFallback;

            if (intent.NeedsClarification && !string.IsNullOrWhiteSpace(intent.ClarificationQuestion))
            {
                reply = intent.ClarificationQuestion;
                usedFallback = true;
            }
            else if (aiClient.IsConfigured)
            {
                (reply, usedFallback) = await ExecuteWithAiAsync(roleLabel, perms, history, message, intent, nowUtc, cancellationToken);
            }
            else
            {
                var direct = await toolExecutor.TryExecuteIntentAsync(intent.Intent, message, perms, cancellationToken);
                reply = direct is not null
                    ? direct.FormattedReply
                    : BuildFallbackReply(intent, roleLabel, perms, providerError: null);
                usedFallback = true;
            }

            await audit.WriteAsync("Assistant.Query", "Assistant", intent.Intent,
                newValues: new { intent.Intent, RoleLabel = roleLabel, UsedFallback = usedFallback }, cancellationToken: cancellationToken);

            var replyUtc = clock.GetUtcNow().UtcDateTime;
            var replyIst = FormatIst(replyUtc);
            await conversationStore.SaveTurnAsync(
                userId,
                conversationId,
                new AssistantTurnDto("user", SanitizeForStorage(message), nowUtc, nowIst),
                new AssistantTurnDto("assistant", SanitizeForStorage(reply), replyUtc, replyIst),
                Math.Clamp(opts.MaxHistoryTurns, 2, 20),
                cancellationToken);

            var response = new AssistantChatResponse(conversationId, reply, intent.Intent, roleLabel, replyUtc, replyIst, usedFallback, prompts);
            if (dupWindow > 0 && !usedFallback)
            {
                cache.Set(dupKey, response, TimeSpan.FromSeconds(dupWindow));
            }
            else if (dupWindow > 0)
            {
                cache.Set(dupKey, response, TimeSpan.FromSeconds(Math.Min(dupWindow, 3)));
            }

            return response;
        }
        finally
        {
            InFlightRequests.TryRemove(dupKey, out _);
        }
    }

    public async Task<Result<IReadOnlyList<AssistantTurnDto>>> GetHistoryAsync(string conversationId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId || !currentUser.IsAuthenticated)
        {
            return CommonErrors.NotAuthenticated;
        }

        if (string.IsNullOrWhiteSpace(conversationId))
        {
            return Error.Validation("Assistant.InvalidConversation", "Conversation id is required.");
        }

        return Result.Success(await conversationStore.GetTurnsAsync(userId, conversationId.Trim(), cancellationToken));
    }

    public async Task<Result> ClearHistoryAsync(string? conversationId, CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } userId || !currentUser.IsAuthenticated)
        {
            return CommonErrors.NotAuthenticated;
        }

        await conversationStore.ClearAsync(userId, string.IsNullOrWhiteSpace(conversationId) ? null : conversationId.Trim(), cancellationToken);
        return Result.Success();
    }

    // ---------------------------------------------------------------- helpers

    private static string NormalizeConversationId(string? id)
    {
        if (!string.IsNullOrWhiteSpace(id))
        {
            var trimmed = id.Trim();
            if (trimmed.Length <= 64 && trimmed.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_'))
            {
                return trimmed;
            }
        }

        return Guid.NewGuid().ToString("N");
    }

    private List<AiChatMessage> BuildAiMessages(
        string roleLabel,
        IReadOnlySet<string> permissions,
        IReadOnlyList<AssistantTurnDto> history,
        string userMessage,
        DateTime nowUtc)
    {
        var todayIst = IndiaTime.DateOf(nowUtc).ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        var timeIst = IndiaTime.Format(nowUtc, "hh:mm tt");

        var systemPrompt =
            $"You are **IIPL IntelliAssist**, the intelligent workplace assistant inside IIPL Attendance Intelligence.\n" +
            $"Current date/time in IST (Asia/Kolkata): {todayIst}, {timeIst} IST.\n" +
            $"Signed-in user role profile: {roleLabel}.\n" +
            $"Has employee profile: {currentUser.EmployeeId.HasValue}.\n" +
            $"Granted permission groups: {SummarizeCapabilities(permissions)}.\n\n" +
            "STRICT RULES:\n" +
            "1. Never invent or guess employee names, attendance check-in/out times, worked hours, leave balances, leave approval status, project status, or task deadlines. Always call the provided tools to read real database records.\n" +
            "2. If a user asks for team/HR/organization-wide metrics where no tool is available to you, state clearly that you can only share data retrieved from authorized tools and never fabricate numbers.\n" +
            "3. Never mention SQL, table names, internal class names, or API keys.\n" +
            "4. If a question is ambiguous, ask one short clarifying question.\n" +
            "5. If the user asks for restricted data outside their permissions, reply exactly: \"Sorry, you don't have permission to access this information.\"\n" +
            "6. For in-app navigation questions, guide accurately using IIPL pages: My attendance (/Dashboard/Me), My history (/Attendance/History), My field visits (/Field/My), My leave (/Leave), Apply for leave (/Leave/Apply), My leave history (/Leave/History), Leave calendar (/Leave/Calendar), Projects (/Projects), My work (/MyWork), My profile (/Account/Profile). Note that self-service attendance regularization is not yet implemented as a portal form; employees should contact their Reporting Manager or HR for missed punches.\n" +
            "7. Keep responses concise, friendly, and formatted with clean markdown bullets where helpful.";

        var messages = new List<AiChatMessage> { new("system", systemPrompt) };
        var take = Math.Clamp(options.Value.MaxHistoryTurns, 2, 20) * 2;
        var charBudget = Math.Clamp(options.Value.MaxHistoryCharsForAi, 1000, 16000);
        var selected = new List<AiChatMessage>();
        var usedChars = 0;

        foreach (var turn in history.TakeLast(take).Reverse())
        {
            var text = turn.Content.Length > 1200 ? turn.Content[..1200] + "..." : turn.Content;
            if (usedChars + text.Length > charBudget && selected.Count > 0)
            {
                break;
            }

            usedChars += text.Length;
            selected.Add(new AiChatMessage(turn.Role == "user" ? "user" : "assistant", text));
        }

        selected.Reverse();
        messages.AddRange(selected);
        messages.Add(new AiChatMessage("user", userMessage));
        return messages;
    }

    private static string BuildFallbackReply(AssistantIntentResult intent, string roleLabel, IReadOnlySet<string> perms, Error? providerError)
    {
        if (intent.Intent == AssistantIntentParser.Intents.Greeting)
        {
            return $"Hello! I am **IIPL IntelliAssist** (`{roleLabel}`). Ask me about your attendance, leave balances, projects, tasks, or how to navigate IIPL Attendance Intelligence.";
        }

        if (intent.Intent == AssistantIntentParser.Intents.LeaveApplyHelp)
        {
            return "Here is how to apply for leave in IIPL Attendance Intelligence:\n\n" +
                   "- Open **Leave management → Apply for leave** (`/Leave/Apply`) from the left sidebar.\n" +
                   "- Select your **Leave type**, **Start date / session**, and **End date / session** (the live preview calculates chargeable working days and remaining balance).\n" +
                   "- Enter your **Reason** and attach a supporting document if required by the leave type rules, then submit.\n" +
                   "- You can track status in **My leave history** (`/Leave/History`).";
        }

        if (intent.Intent == AssistantIntentParser.Intents.AttendanceRegularizationHelp)
        {
            return "Here is how missed punches and regularization work in IIPL Attendance Intelligence:\n\n" +
                   "- If a punch-out is missed, the end-of-day reset closes the day at midnight IST without inventing a check-out time and marks the day as **Incomplete** in **My history** (`/Attendance/History`).\n" +
                   "- Self-service attendance regularization submission is not yet available as an online form in this release.\n" +
                   "- Please contact your **Reporting Manager** or **HR** (or reach out via **Teams**) to review and address any missed attendance entry.";
        }

        if (intent.Intent == AssistantIntentParser.Intents.AppHelp)
        {
            return "You can access key features from the left navigation menu:\n\n" +
                   "- **My attendance** (`/Dashboard/Me`) — punch in/out and view today's activity.\n" +
                   "- **My history** (`/Attendance/History`) — review daily attendance records.\n" +
                   "- **Apply for leave** (`/Leave/Apply`) & **My leave** (`/Leave`) — check balances and submit leave.\n" +
                   "- **Projects** (`/Projects`) & **My work** (`/MyWork`) — track assigned projects, tasks, and work updates.\n" +
                   "- **My profile** (`/Account/Profile`) — update permitted contact details.";
        }

        if (providerError is not null && intent.Intent == AssistantIntentParser.Intents.GeneralUnknown)
        {
            return "The AI language service is temporarily unavailable right now. Please try one of the suggested workplace questions or rephrase your question about attendance, leaves, projects, or tasks.";
        }

        if (intent.Intent == AssistantIntentParser.Intents.GeneralUnknown)
        {
            return "I didn't quite catch that. Could you clarify whether you are asking about **attendance**, **leaves**, **projects**, or **tasks**?";
        }

        // Known data intent detected accurately, awaiting Step 4/5 database tool wiring
        return $"I understood your request (**intent: `{intent.Intent}`**) under your `{roleLabel}` permissions.\n\n" +
               "- Your authorization check passed.\n" +
               "- Live database query execution for this module will be connected in **Steps 4–5** so real records are returned directly from the IIPL services without inventing any data.";
    }

    internal static bool IsAuthorizedForIntent(string? permissionGroup, IReadOnlySet<string> perms, bool hasEmployeeProfile) =>
        permissionGroup switch
        {
            null => true,
            "Attendance.Self" => hasEmployeeProfile && perms.Contains(Permissions.Attendance.Mark),
            "Field.Self" => hasEmployeeProfile && perms.Contains(Permissions.Field.Perform),
            "Leave.Self" => hasEmployeeProfile && perms.Contains(Permissions.Leave.Apply),
            "Leave.Calendar" => perms.Contains(Permissions.Leave.ViewCalendar) || (hasEmployeeProfile && perms.Contains(Permissions.Leave.Apply)),
            "Projects.View" => perms.Contains(Permissions.Projects.View) || perms.Contains(Permissions.Projects.ViewAllEmployeeTasks),
            "Projects.Org" => perms.Contains(Permissions.Projects.ViewReports) && perms.Contains(Permissions.Projects.ViewAllEmployeeTasks),
            "Projects.Reports" => perms.Contains(Permissions.Projects.ViewReports) || perms.Contains(Permissions.Projects.ViewEmployeeWorkReports),
            "Projects.WorkReports" => perms.Contains(Permissions.Projects.ViewEmployeeWorkReports) || perms.Contains(Permissions.Projects.ViewAllEmployeeTasks),
            "Attendance.Org" => perms.Contains(Permissions.Dashboard.ViewManagement) && perms.Contains(Permissions.Attendance.ViewAll),
            "Attendance.Scoped" => perms.Contains(Permissions.Dashboard.ViewManagement)
                && (perms.Contains(Permissions.Attendance.ViewAll)
                    || perms.Contains(Permissions.Attendance.ViewDepartment)
                    || perms.Contains(Permissions.Attendance.ViewTeam)),
            "Leave.Approvals" => perms.Contains(Permissions.Leave.ViewAll)
                || perms.Contains(Permissions.Leave.ApproveStandard)
                || perms.Contains(Permissions.Leave.ApproveEscalated),
            "Leave.Reports" => perms.Contains(Permissions.Leave.ViewReports),
            "Employees.Org" => perms.Contains(Permissions.Organization.View)
                || perms.Contains(Permissions.Employees.Manage)
                || (perms.Contains(Permissions.Dashboard.ViewManagement) && perms.Contains(Permissions.Attendance.ViewAll)),
            "Employees.Scoped" => perms.Contains(Permissions.Employees.View) || perms.Contains(Permissions.Employees.Manage),
            _ => false,
        };

    private static string ResolveRoleLabel(IReadOnlySet<string> perms)
    {
        if (perms.Contains(Permissions.Attendance.ViewAll) && perms.Contains(Permissions.Dashboard.ViewManagement)
            && (perms.Contains(Permissions.System.ManageRoles) || perms.Contains(Permissions.Leave.ApproveEscalated)
                || (perms.Contains(Permissions.Projects.ViewAllEmployeeTasks) && perms.Contains(Permissions.Projects.ViewReports))))
        {
            return "Super Admin / Executive";
        }

        if (perms.Contains(Permissions.Leave.ApproveStandard) || perms.Contains(Permissions.Employees.Manage)
            || (perms.Contains(Permissions.Attendance.ViewAll) && perms.Contains(Permissions.Leave.ViewAll)))
        {
            return "HR";
        }

        if (perms.Contains(Permissions.Dashboard.ViewManagement)
            && (perms.Contains(Permissions.Attendance.ViewTeam) || perms.Contains(Permissions.Attendance.ViewDepartment)
                || perms.Contains(Permissions.Attendance.ViewAll) || perms.Contains(Permissions.Projects.ViewReports)))
        {
            return "Manager";
        }

        return "Employee";
    }

    private static List<string> BuildSuggestedPrompts(IReadOnlySet<string> perms, bool hasEmployeeProfile)
    {
        var canViewAllAtt = perms.Contains(Permissions.Attendance.ViewAll);
        var canViewDeptAtt = perms.Contains(Permissions.Attendance.ViewDepartment);
        var canViewTeamAtt = perms.Contains(Permissions.Attendance.ViewTeam);
        var canMark = perms.Contains(Permissions.Attendance.Mark);
        var canMgmt = perms.Contains(Permissions.Dashboard.ViewManagement);

        var canLeaveApply = perms.Contains(Permissions.Leave.Apply);
        var canLeaveAll = perms.Contains(Permissions.Leave.ViewAll) || perms.Contains(Permissions.Leave.ApproveStandard) || perms.Contains(Permissions.Leave.ApproveEscalated);

        var canProjView = perms.Contains(Permissions.Projects.View);
        var canProjOwn = perms.Contains(Permissions.Projects.UpdateOwnTasks);
        var canProjReports = perms.Contains(Permissions.Projects.ViewReports);
        var canProjWorkReports = perms.Contains(Permissions.Projects.ViewEmployeeWorkReports);
        var canProjAllTasks = perms.Contains(Permissions.Projects.ViewAllEmployeeTasks);

        var role = ResolveRoleLabel(perms);
        var list = new List<string>();

        if (role == "Super Admin / Executive")
        {
            if (canViewAllAtt && canMgmt)
            {
                list.Add("Show today's overall attendance.");
                list.Add("Give me the monthly attendance summary.");
            }
            if (canLeaveAll) { list.Add("Show pending leave approvals."); }
            if (canProjReports && canProjAllTasks) { list.Add("Give me the overall project progress."); }
            if (canViewAllAtt && canMgmt) { list.Add("Show department-wise workforce statistics."); }
        }
        else if (role == "HR")
        {
            if (canLeaveAll) { list.Add("Show pending leave applications."); }
            if ((canViewAllAtt || canViewDeptAtt || canViewTeamAtt) && canMgmt) { list.Add("Show today's employee attendance."); }
            if ((canViewAllAtt || canViewDeptAtt) && canMgmt) { list.Add("Give me the department-wise attendance summary."); }
            if ((canViewAllAtt || canViewDeptAtt || canViewTeamAtt) && canMgmt) { list.Add("Find employees with missing attendance."); }
            if (list.Count < 4 && canMark && hasEmployeeProfile) { list.Add("What is my attendance today?"); }
        }
        else if (role == "Manager")
        {
            if ((canViewTeamAtt || canViewDeptAtt || canViewAllAtt) && canMgmt) { list.Add("Show my team's attendance."); }
            if (canProjView && (canProjReports || canProjWorkReports || canProjOwn))
            {
                list.Add("Which tasks are pending?");
                list.Add("Show my project progress.");
            }
            if (canProjReports || canProjWorkReports) { list.Add("Which assignments are delayed?"); }
            if (list.Count == 0 && canViewAllAtt && canMgmt)
            {
                list.Add("Show today's overall attendance.");
                list.Add("Give me the monthly attendance summary.");
                list.Add("Show department-wise workforce statistics.");
            }
            else if (list.Count < 4 && canMark && hasEmployeeProfile)
            {
                list.Add("What is my attendance today?");
            }
        }
        else
        {
            if (canMark && hasEmployeeProfile) { list.Add("What is my attendance today?"); }
            if (canLeaveApply && hasEmployeeProfile) { list.Add("Show my leave balance."); }
            if (canProjOwn && hasEmployeeProfile) { list.Add("What are my pending tasks?"); }
            if (canProjView && hasEmployeeProfile) { list.Add("Show my assigned projects."); }
            if (canLeaveApply && hasEmployeeProfile) { list.Add("How can I apply for leave?"); }
        }

        return list;
    }

    private static string SummarizeCapabilities(IReadOnlySet<string> perms)
    {
        var caps = new List<string>();
        if (perms.Contains(Permissions.Attendance.Mark)) { caps.Add("OwnAttendance"); }
        if (perms.Contains(Permissions.Attendance.ViewTeam)) { caps.Add("TeamAttendance"); }
        if (perms.Contains(Permissions.Attendance.ViewDepartment)) { caps.Add("DepartmentAttendance"); }
        if (perms.Contains(Permissions.Attendance.ViewAll)) { caps.Add("OrganizationAttendance"); }
        if (perms.Contains(Permissions.Leave.Apply)) { caps.Add("OwnLeave"); }
        if (perms.Contains(Permissions.Leave.ViewAll) || perms.Contains(Permissions.Leave.ApproveStandard) || perms.Contains(Permissions.Leave.ApproveEscalated)) { caps.Add("LeaveApprovals"); }
        if (perms.Contains(Permissions.Projects.View)) { caps.Add("Projects"); }
        if (perms.Contains(Permissions.Projects.ViewReports)) { caps.Add("ProjectReports"); }
        if (perms.Contains(Permissions.Employees.View)) { caps.Add("Employees"); }
        return caps.Count == 0 ? "None" : string.Join(", ", caps);
    }

    private async Task<(string Reply, bool UsedFallback)> ExecuteWithAiAsync(
        string roleLabel,
        IReadOnlySet<string> perms,
        IReadOnlyList<AssistantTurnDto> history,
        string message,
        AssistantIntentResult intent,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        var aiMessages = BuildAiMessages(roleLabel, perms, history, message, nowUtc);
        var tools = toolExecutor.GetAuthorizedTools(perms, currentUser.EmployeeId.HasValue);
        var aiResult = await aiClient.CompleteAsync(new AiCompletionRequest(aiMessages, tools.Count > 0 ? tools : null), cancellationToken);

        if (aiResult.IsSuccess && aiResult.Value.ToolCalls.Count > 0)
        {
            aiMessages.Add(new AiChatMessage("assistant", aiResult.Value.Content, ToolCalls: aiResult.Value.ToolCalls));
            AssistantToolOutcome? lastOutcome = null;

            foreach (var tc in aiResult.Value.ToolCalls.Take(3))
            {
                lastOutcome = await toolExecutor.ExecuteToolAsync(tc.Name, tc.ArgumentsJson, perms, cancellationToken);
                aiMessages.Add(new AiChatMessage("tool", lastOutcome.JsonPayload, ToolCallId: tc.Id));
            }

            var finalResult = await aiClient.CompleteAsync(new AiCompletionRequest(aiMessages), cancellationToken);
            if (finalResult.IsSuccess && !string.IsNullOrWhiteSpace(finalResult.Value.Content))
            {
                return (finalResult.Value.Content!.Trim(), false);
            }

            if (lastOutcome is not null)
            {
                return (lastOutcome.FormattedReply, true);
            }
        }

        if (aiResult.IsSuccess && !string.IsNullOrWhiteSpace(aiResult.Value.Content))
        {
            // Ensure high-confidence personal/workspace data questions always return real database records even if a model skipped tool calls.
            if (intent.Confidence >= 0.88)
            {
                var direct = await toolExecutor.TryExecuteIntentAsync(intent.Intent, message, perms, cancellationToken);
                if (direct is not null)
                {
                    return (direct.FormattedReply, false);
                }
            }

            return (aiResult.Value.Content!.Trim(), false);
        }

        logger.LogWarning("AI provider {Provider} unavailable for user {UserId}: {Code}",
            aiClient.ProviderName, currentUser.UserId, aiResult.IsFailure ? aiResult.Error.Code : "EmptyContent");
        var fallback = await toolExecutor.TryExecuteIntentAsync(intent.Intent, message, perms, cancellationToken);
        return fallback is not null
            ? (fallback.FormattedReply, true)
            : (BuildFallbackReply(intent, roleLabel, perms, aiResult.IsFailure ? aiResult.Error : null), true);
    }

    private static string FormatIst(DateTime utc) => IndiaTime.Format(utc, "hh:mm tt") + " IST";

    private static string BuildDuplicateKey(int userId, string conversationId, string message)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(message.ToLowerInvariant()));
        return string.Create(CultureInfo.InvariantCulture, $"ia:dup:{userId}:{conversationId}:{Convert.ToHexString(hash)}");
    }

    internal static string SanitizeForStorage(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        var cleaned = SecretTokenRegex().Replace(text, "$1[REDACTED]");
        return cleaned.Length > 2000 ? cleaned[..2000] : cleaned;
    }

    [GeneratedRegex(@"(?i)\b(bearer\s+|api[_-]?key\s*[:=]\s*|password\s*[:=]\s*|secret\s*[:=]\s*)([A-Za-z0-9\-._~+/=]{6,})")]
    private static partial Regex SecretTokenRegex();
}

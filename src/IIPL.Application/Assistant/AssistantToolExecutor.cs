using System.Globalization;
using System.Text;
using System.Text.Json;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Application.Dashboard;
using IIPL.Application.Dependencies;
using IIPL.Application.Employees;
using IIPL.Application.Field;
using IIPL.Application.Leave;
using IIPL.Application.Organization;
using IIPL.Application.ProjectMonitoring;
using IIPL.Application.ProjectReports;
using IIPL.Application.Projects;
using IIPL.Application.Workload;
using IIPL.Domain.Attendance;
using IIPL.Domain.Leave;
using IIPL.Domain.Organization;
using IIPL.Domain.Projects;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;
using AttendanceServiceNs = IIPL.Application.Attendance;

namespace IIPL.Application.Assistant;

public sealed record AssistantToolOutcome(bool Allowed, string JsonPayload, string FormattedReply);

public interface IAssistantToolExecutor
{
    IReadOnlyList<AiToolDefinition> GetAuthorizedTools(IReadOnlySet<string> permissions, bool hasEmployeeProfile);
    Task<AssistantToolOutcome> ExecuteToolAsync(string toolName, string argumentsJson, IReadOnlySet<string> permissions, CancellationToken cancellationToken = default);
    Task<AssistantToolOutcome?> TryExecuteIntentAsync(string intent, string userMessage, IReadOnlySet<string> permissions, CancellationToken cancellationToken = default);
}

/// <summary>
/// Executes permission-checked, read-only workplace queries by reusing existing Application services.
/// Never executes arbitrary SQL and never exposes unauthorized employee or organizational records.
/// </summary>
public sealed class AssistantToolExecutor(
    ICurrentUser currentUser,
    IApplicationDbContext db,
    IDataScopeService dataScope,
    AttendanceServiceNs.IAttendanceService attendanceService,
    IDashboardService dashboardService,
    IEmployeeService employeeService,
    IOrganizationService organizationService,
    IFieldService fieldService,
    ILeaveBalanceService leaveBalanceService,
    ILeaveApplicationService leaveApplicationService,
    ILeaveApprovalService leaveApprovalService,
    ILeaveReportService leaveReportService,
    ILeaveConfigurationService leaveConfigService,
    IHolidayService holidayService,
    IProjectService projectService,
    IProjectTaskService projectTaskService,
    IWorkUpdateService workUpdateService,
    IProjectMonitoringService projectMonitoringService,
    IProjectReportService projectReportService,
    IDependencyService dependencyService,
    IDependencyAnalysisService dependencyAnalysisService,
    IWorkloadService workloadService,
    IMemoryCache cache,
    IOptions<IntelliAssistOptions> options,
    TimeProvider clock) : IAssistantToolExecutor
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static class ToolNames
    {
        public const string GetMyAttendanceToday = "get_my_attendance_today";
        public const string GetMyAttendanceHistory = "get_my_attendance_history";
        public const string GetMyMonthlyAttendance = "get_my_monthly_attendance";
        public const string GetMyFieldVisits = "get_my_field_visits";
        public const string GetMyLeaveBalance = "get_my_leave_balance";
        public const string GetMyLeaveRequests = "get_my_leave_requests";
        public const string GetMyLeavePolicyAndHolidays = "get_my_leave_policy_and_holidays";
        public const string GetMyAssignedProjects = "get_my_assigned_projects";
        public const string GetMyTasks = "get_my_tasks";
        public const string GetMyTaskDependencies = "get_my_task_dependencies";

        // HR / Manager / Super Admin tools
        public const string GetScopedAttendanceSummary = "get_scoped_attendance_summary";
        public const string GetScopedDepartmentAttendance = "get_scoped_department_attendance";
        public const string GetScopedMissingAttendance = "get_scoped_missing_attendance";
        public const string GetScopedMonthlyAttendance = "get_scoped_monthly_attendance";
        public const string SearchEmployeeAttendance = "search_employee_attendance";
        public const string GetScopedLeaveRequests = "get_scoped_leave_requests";
        public const string GetDepartmentLeaveSummary = "get_department_leave_summary";
        public const string SearchEmployeesAndWorkforce = "search_employees_and_workforce";
        public const string GetScopedProjectProgress = "get_scoped_project_progress";
        public const string GetScopedDelayedAndPendingTasks = "get_scoped_delayed_and_pending_tasks";
        public const string GetTeamWorkloadSummary = "get_team_workload_summary";
    }

    public IReadOnlyList<AiToolDefinition> GetAuthorizedTools(IReadOnlySet<string> permissions, bool hasEmployeeProfile)
    {
        var tools = new List<AiToolDefinition>();
        if (hasEmployeeProfile && permissions.Contains(Permissions.Attendance.Mark))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetMyAttendanceToday,
                "Gets the logged-in employee's attendance summary for today (check-in, check-out, worked duration, status, shift, office) in IST.",
                new { type = "object", properties = new { } }));
            tools.Add(new AiToolDefinition(ToolNames.GetMyAttendanceHistory,
                "Gets the logged-in employee's attendance history for a date range (e.g. yesterday or last N days), including missed punches or incomplete days.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        days = new { type = "integer", description = "Number of past days to inspect (default 7, max 60)." },
                        yesterdayOnly = new { type = "boolean", description = "Set true when user asks specifically about yesterday." },
                    },
                }));
            tools.Add(new AiToolDefinition(ToolNames.GetMyMonthlyAttendance,
                "Gets the logged-in employee's monthly attendance counts (Present, Late, HalfDay, Absent, FieldDuty, Incomplete, WeeklyOff, total hours).",
                new
                {
                    type = "object",
                    properties = new
                    {
                        year = new { type = "integer", description = "4-digit year (defaults to current IST year)." },
                        month = new { type = "integer", description = "Month 1-12 (defaults to current IST month)." },
                    },
                }));
        }

        if (hasEmployeeProfile && permissions.Contains(Permissions.Field.Perform))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetMyFieldVisits,
                "Gets the logged-in employee's upcoming or recent field assignments and field visit check-in/out records.",
                new { type = "object", properties = new { includeHistory = new { type = "boolean" } } }));
        }

        if (hasEmployeeProfile && permissions.Contains(Permissions.Leave.Apply))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetMyLeaveBalance,
                "Gets the logged-in employee's leave balance per leave type (allocated, used, pending, remaining) for a year.",
                new { type = "object", properties = new { year = new { type = "integer" } } }));
            tools.Add(new AiToolDefinition(ToolNames.GetMyLeaveRequests,
                "Gets the logged-in employee's leave applications (pending, approved, rejected, cancelled) and status details.",
                new { type = "object", properties = new { status = new { type = "string", description = "Optional: Pending, Approved, Rejected, Cancelled." } } }));
            tools.Add(new AiToolDefinition(ToolNames.GetMyLeavePolicyAndHolidays,
                "Gets configured leave types, notice/backdate/attachment rules, employee leave policy entitlements, and upcoming holidays.",
                new { type = "object", properties = new { } }));
        }
        else if (permissions.Contains(Permissions.Leave.ViewCalendar))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetMyLeavePolicyAndHolidays,
                "Gets upcoming company holidays for the current year.",
                new { type = "object", properties = new { } }));
        }

        if (hasEmployeeProfile && (permissions.Contains(Permissions.Projects.View) || permissions.Contains(Permissions.Projects.UpdateOwnTasks)))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetMyAssignedProjects,
                "Gets the logged-in employee's assigned projects, roles, progress percentage, and task counts.",
                new { type = "object", properties = new { } }));
            tools.Add(new AiToolDefinition(ToolNames.GetMyTasks,
                "Gets tasks assigned to the logged-in employee, including status, priority, progress, deadlines, and overdue/blocked state.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        openOnly = new { type = "boolean", description = "True to list only open/pending tasks." },
                        overdueOnly = new { type = "boolean", description = "True to list only overdue tasks." },
                    },
                }));
            tools.Add(new AiToolDefinition(ToolNames.GetMyTaskDependencies,
                "Gets prerequisite and dependent tasks/modules for the logged-in employee's open or blocked tasks.",
                new { type = "object", properties = new { } }));
        }

        // Scoped management / HR / Super Admin tools
        if (permissions.Contains(Permissions.Dashboard.ViewManagement)
            && (permissions.Contains(Permissions.Attendance.ViewAll) || permissions.Contains(Permissions.Attendance.ViewDepartment) || permissions.Contains(Permissions.Attendance.ViewTeam)))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetScopedAttendanceSummary,
                "Gets today's attendance summary, late arrivals, and live activity within the caller's authorized scope (team, department, or organization).",
                new { type = "object", properties = new { search = new { type = "string", description = "Optional employee name or code filter." } } }));
            tools.Add(new AiToolDefinition(ToolNames.GetScopedDepartmentAttendance,
                "Gets department-wise attendance breakdown (total, present, late, absent) within the caller's authorized scope.",
                new { type = "object", properties = new { } }));
            tools.Add(new AiToolDefinition(ToolNames.GetScopedMissingAttendance,
                "Lists employees with missing/incomplete/not-checked-in attendance within the caller's authorized scope.",
                new { type = "object", properties = new { } }));
            tools.Add(new AiToolDefinition(ToolNames.GetScopedMonthlyAttendance,
                "Gets monthly attendance statistics and trends within the caller's authorized scope.",
                new { type = "object", properties = new { year = new { type = "integer" }, month = new { type = "integer" } } }));
            tools.Add(new AiToolDefinition(ToolNames.SearchEmployeeAttendance,
                "Gets attendance details for a specific employee by name or code within the caller's authorized scope.",
                new { type = "object", properties = new { search = new { type = "string" } } }));
        }

        if (permissions.Contains(Permissions.Leave.ViewAll) || permissions.Contains(Permissions.Leave.ApproveStandard) || permissions.Contains(Permissions.Leave.ApproveEscalated))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetScopedLeaveRequests,
                "Gets leave applications and approval queue statistics (pending, approved, rejected) permitted by the caller's leave permissions.",
                new
                {
                    type = "object",
                    properties = new
                    {
                        search = new { type = "string" },
                        status = new { type = "string" },
                        pendingOnly = new { type = "boolean" },
                    },
                }));
        }

        if (permissions.Contains(Permissions.Leave.ViewReports))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetDepartmentLeaveSummary,
                "Gets department-wise leave statistics (approved and pending days per department and leave type).",
                new { type = "object", properties = new { } }));
        }

        if (permissions.Contains(Permissions.Employees.View) || permissions.Contains(Permissions.Employees.Manage) || permissions.Contains(Permissions.Organization.View))
        {
            tools.Add(new AiToolDefinition(ToolNames.SearchEmployeesAndWorkforce,
                "Searches employees within scope and returns department-wise workforce counts.",
                new { type = "object", properties = new { search = new { type = "string" } } }));
        }

        if (permissions.Contains(Permissions.Projects.ViewReports))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetScopedProjectProgress,
                "Gets progress, status, and task completion across projects the caller can monitor.",
                new { type = "object", properties = new { } }));
            tools.Add(new AiToolDefinition(ToolNames.GetScopedDelayedAndPendingTasks,
                "Gets delayed/overdue tasks, pending tasks, and project dependency bottlenecks within authorized projects.",
                new { type = "object", properties = new { } }));
        }

        if (permissions.Contains(Permissions.Projects.ViewEmployeeWorkReports) || permissions.Contains(Permissions.Projects.ViewAllEmployeeTasks))
        {
            tools.Add(new AiToolDefinition(ToolNames.GetTeamWorkloadSummary,
                "Gets team/employee workload analytics, pending assignments, and overloaded or unassigned indicators.",
                new { type = "object", properties = new { } }));
        }

        return tools;
    }

    public Task<AssistantToolOutcome> ExecuteToolAsync(string toolName, string argumentsJson, IReadOnlySet<string> permissions, CancellationToken cancellationToken = default)
    {
        var args = ParseArgs(argumentsJson);
        return toolName switch
        {
            ToolNames.GetMyAttendanceToday => GetMyAttendanceTodayAsync(permissions, cancellationToken),
            ToolNames.GetMyAttendanceHistory => GetMyAttendanceHistoryAsync(permissions,
                yesterdayOnly: GetBool(args, "yesterdayOnly") ?? false,
                days: GetInt(args, "days") ?? 14,
                isMissingPunchQuery: false,
                cancellationToken),
            ToolNames.GetMyMonthlyAttendance => GetMyMonthlyAttendanceAsync(permissions, GetInt(args, "year"), GetInt(args, "month"), cancellationToken),
            ToolNames.GetMyFieldVisits => GetMyFieldVisitsAsync(permissions, GetBool(args, "includeHistory") ?? false, cancellationToken),
            ToolNames.GetMyLeaveBalance => GetMyLeaveBalanceAsync(permissions, GetInt(args, "year"), cancellationToken),
            ToolNames.GetMyLeaveRequests => GetMyLeaveRequestsAsync(permissions, GetString(args, "status"), cancellationToken),
            ToolNames.GetMyLeavePolicyAndHolidays => GetLeavePolicyAndHolidaysAsync(permissions, cancellationToken),
            ToolNames.GetMyAssignedProjects => GetMyProjectsAsync(permissions, cancellationToken),
            ToolNames.GetMyTasks => GetMyTasksAsync(permissions, GetBool(args, "openOnly") ?? true, GetBool(args, "overdueOnly") ?? false, cancellationToken),
            ToolNames.GetMyTaskDependencies => GetMyTaskDependenciesAsync(permissions, cancellationToken),
            ToolNames.GetScopedAttendanceSummary => GetScopedAttendanceSummaryAsync(permissions, GetString(args, "search"), requireOrgScope: false, cancellationToken),
            ToolNames.GetScopedDepartmentAttendance => GetScopedDepartmentAttendanceAsync(permissions, cancellationToken),
            ToolNames.GetScopedMissingAttendance => GetScopedMissingAttendanceAsync(permissions, cancellationToken),
            ToolNames.GetScopedMonthlyAttendance => GetScopedMonthlyAttendanceAsync(permissions, GetInt(args, "year"), GetInt(args, "month"), requireOrgScope: false, cancellationToken),
            ToolNames.SearchEmployeeAttendance => SearchEmployeeAttendanceAsync(permissions, GetString(args, "search"), cancellationToken),
            ToolNames.GetScopedLeaveRequests => GetScopedLeaveRequestsAsync(permissions, GetString(args, "search"), GetString(args, "status"), GetBool(args, "pendingOnly") ?? false, cancellationToken),
            ToolNames.GetDepartmentLeaveSummary => GetDepartmentLeaveSummaryAsync(permissions, cancellationToken),
            ToolNames.SearchEmployeesAndWorkforce => SearchEmployeesAndWorkforceAsync(permissions, GetString(args, "search"), includeWorkforceSummary: true, cancellationToken),
            ToolNames.GetScopedProjectProgress => GetScopedProjectProgressAsync(permissions, requireOrgScope: false, cancellationToken),
            ToolNames.GetScopedDelayedAndPendingTasks => GetScopedDelayedAndPendingTasksAsync(permissions, cancellationToken),
            ToolNames.GetTeamWorkloadSummary => GetTeamWorkloadSummaryAsync(permissions, cancellationToken),
            _ => Task.FromResult(DeniedOutcome()),
        };
    }

    public async Task<AssistantToolOutcome?> TryExecuteIntentAsync(string intent, string userMessage, IReadOnlySet<string> permissions, CancellationToken cancellationToken = default)
    {
        var lower = (userMessage ?? string.Empty).ToLowerInvariant();
        var today = TodayIst();

        switch (intent)
        {
            case AssistantIntentParser.Intents.AttendanceToday:
                return await GetMyAttendanceTodayAsync(permissions, cancellationToken);

            case AssistantIntentParser.Intents.AttendanceYesterday:
                return await GetMyAttendanceHistoryAsync(permissions, yesterdayOnly: true, days: 1, isMissingPunchQuery: false, cancellationToken);

            case AssistantIntentParser.Intents.AttendanceHistory:
                return await GetMyAttendanceHistoryAsync(permissions, yesterdayOnly: false, days: 14, isMissingPunchQuery: false, cancellationToken);

            case AssistantIntentParser.Intents.AttendanceRegularizationHelp:
                return await GetMyAttendanceHistoryAsync(permissions, yesterdayOnly: false, days: 30, isMissingPunchQuery: true, cancellationToken);

            case AssistantIntentParser.Intents.AttendanceMonthly:
                var (year, month) = ParseMonthYear(lower, today);
                return await GetMyMonthlyAttendanceAsync(permissions, year, month, cancellationToken);

            case AssistantIntentParser.Intents.FieldVisits:
                return await GetMyFieldVisitsAsync(permissions, includeHistory: lower.Contains("history", StringComparison.Ordinal) || lower.Contains("past", StringComparison.Ordinal), cancellationToken);

            case AssistantIntentParser.Intents.LeaveBalance:
                return await GetMyLeaveBalanceAsync(permissions, today.Year, cancellationToken);

            case AssistantIntentParser.Intents.LeaveRequests:
                return await GetMyLeaveRequestsAsync(permissions, ParseLeaveStatusText(lower), cancellationToken);

            case AssistantIntentParser.Intents.LeavePolicyHelp:
            case AssistantIntentParser.Intents.Holidays:
                return await GetLeavePolicyAndHolidaysAsync(permissions, cancellationToken);

            case AssistantIntentParser.Intents.MyProjects:
                return await GetMyProjectsAsync(permissions, cancellationToken);

            case AssistantIntentParser.Intents.MyTasks:
                var includeClosed = lower.Contains("all", StringComparison.Ordinal) || lower.Contains("completed", StringComparison.Ordinal);
                var overdueOnly = lower.Contains("overdue", StringComparison.Ordinal) || lower.Contains("delayed", StringComparison.Ordinal);
                return await GetMyTasksAsync(permissions, openOnly: !includeClosed, overdueOnly: overdueOnly, cancellationToken);

            case AssistantIntentParser.Intents.MyTaskDependencies:
                return await GetMyTaskDependenciesAsync(permissions, cancellationToken);

            // HR / Manager / Super Admin
            case AssistantIntentParser.Intents.OrgAttendanceToday:
                return await GetScopedAttendanceSummaryAsync(permissions, search: null, requireOrgScope: true, cancellationToken);

            case AssistantIntentParser.Intents.EmployeeAttendanceToday:
            case AssistantIntentParser.Intents.TeamAttendance:
                return await GetScopedAttendanceSummaryAsync(permissions, search: null, requireOrgScope: false, cancellationToken);

            case AssistantIntentParser.Intents.DepartmentAttendance:
                return await GetScopedDepartmentAttendanceAsync(permissions, cancellationToken);

            case AssistantIntentParser.Intents.MissingAttendance:
                return await GetScopedMissingAttendanceAsync(permissions, cancellationToken);

            case AssistantIntentParser.Intents.OrgAttendanceMonthly:
                var (orgYear, orgMonth) = ParseMonthYear(lower, today);
                return await GetScopedMonthlyAttendanceAsync(permissions, orgYear, orgMonth, requireOrgScope: true, cancellationToken);

            case AssistantIntentParser.Intents.EmployeeAttendanceLookup:
                return await SearchEmployeeAttendanceAsync(permissions, AssistantIntentParser.ExtractSearchTarget(userMessage), cancellationToken);

            case AssistantIntentParser.Intents.PendingLeaves:
                return await GetScopedLeaveRequestsAsync(permissions, search: null, statusText: ParseLeaveStatusText(lower) ?? "Pending", pendingOnly: !lower.Contains("approved", StringComparison.Ordinal) && !lower.Contains("rejected", StringComparison.Ordinal), cancellationToken);

            case AssistantIntentParser.Intents.LeaveSearch:
                return await GetScopedLeaveRequestsAsync(permissions, search: AssistantIntentParser.ExtractSearchTarget(userMessage), statusText: ParseLeaveStatusText(lower), pendingOnly: false, cancellationToken);

            case AssistantIntentParser.Intents.DepartmentLeaveSummary:
                return await GetDepartmentLeaveSummaryAsync(permissions, cancellationToken);

            case AssistantIntentParser.Intents.EmployeeSearch:
                return await SearchEmployeesAndWorkforceAsync(permissions, AssistantIntentParser.ExtractSearchTarget(userMessage), includeWorkforceSummary: false, cancellationToken);

            case AssistantIntentParser.Intents.WorkforceStats:
                return await SearchEmployeesAndWorkforceAsync(permissions, search: null, includeWorkforceSummary: true, cancellationToken);

            case AssistantIntentParser.Intents.OverallProjectProgress:
                return await GetScopedProjectProgressAsync(permissions, requireOrgScope: true, cancellationToken);

            case AssistantIntentParser.Intents.ScopedProjectProgress:
                return await GetScopedProjectProgressAsync(permissions, requireOrgScope: false, cancellationToken);

            case AssistantIntentParser.Intents.DelayedAssignments:
                return await GetScopedDelayedAndPendingTasksAsync(permissions, cancellationToken);

            case AssistantIntentParser.Intents.PendingTeamTasks:
                return await GetScopedPendingTasksAsync(permissions, cancellationToken);

            case AssistantIntentParser.Intents.TeamWorkload:
                return await GetTeamWorkloadSummaryAsync(permissions, cancellationToken);

            default:
                return null;
        }
    }

    // ---------------------------------------------------------------- attendance

    private async Task<AssistantToolOutcome> GetMyAttendanceTodayAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (!currentUser.EmployeeId.HasValue || !permissions.Contains(Permissions.Attendance.Mark))
        {
            return DeniedOutcome();
        }

        var res = await attendanceService.GetTodayAsync(ct);
        if (res.IsFailure)
        {
            return UnavailableOutcome(res.Error.Message);
        }

        var t = res.Value;
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var activeExtraMinutes = t.IsCheckedIn && t.OpenSessionStartUtc is { } start
            ? (int)Math.Max(0, Math.Floor((nowUtc - start).TotalMinutes))
            : 0;
        var liveWorkedMinutes = t.CompletedWorkedMinutes + activeExtraMinutes;

        var checkIn = t.FirstCheckInUtc is { } ci ? IndiaTime.Format(ci, "hh:mm tt") + " IST" : "Not recorded";
        var checkOut = t.LastCheckOutUtc is { } co ? IndiaTime.Format(co, "hh:mm tt") + " IST" : "Not recorded";
        var statusLabel = t.Status?.ToString() ?? (t.IsWeeklyOff ? "WeeklyOff" : "Not checked in");

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Here is your attendance summary for today (**{t.Date:dd MMM yyyy}**):");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Check-in:** {checkIn}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Check-out:** {checkOut}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Working duration:** {FormatMinutes(liveWorkedMinutes)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Attendance status:** {statusLabel}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Shift:** {t.ShiftName} ({t.ShiftStart:hh\\:mm}–{t.ShiftEnd:hh\\:mm})");
        if (t.LateMinutes > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Late by:** {t.LateMinutes} min");
        }
        if (t.Office is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Assigned office:** {t.Office.Name}");
        }

        if (t.IsCheckedIn)
        {
            sb.AppendLine();
            sb.Append("Your attendance duration will continue updating while your work session is active.");
        }

        var json = JsonSerializer.Serialize(new
        {
            Date = t.Date.ToString("yyyy-MM-dd", Inv),
            Status = statusLabel,
            t.IsCheckedIn,
            FirstCheckInIst = checkIn,
            LastCheckOutIst = checkOut,
            WorkingDuration = FormatMinutes(liveWorkedMinutes),
            LiveWorkedMinutes = liveWorkedMinutes,
            t.LateMinutes,
            t.ShiftName,
            ShiftStart = t.ShiftStart.ToString("HH:mm", Inv),
            ShiftEnd = t.ShiftEnd.ToString("HH:mm", Inv),
            t.IsWeeklyOff,
            Office = t.Office?.Name,
        });

        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetMyAttendanceHistoryAsync(
        IReadOnlySet<string> permissions,
        bool yesterdayOnly,
        int days,
        bool isMissingPunchQuery,
        CancellationToken ct)
    {
        if (!currentUser.EmployeeId.HasValue || !permissions.Contains(Permissions.Attendance.Mark))
        {
            return DeniedOutcome();
        }

        var today = TodayIst();
        var clamped = Math.Clamp(days, 1, 60);
        var from = yesterdayOnly ? today.AddDays(-1) : today.AddDays(-clamped);
        var to = yesterdayOnly ? today.AddDays(-1) : today;

        var res = await attendanceService.GetMyHistoryAsync(from, to, ct);
        if (res.IsFailure)
        {
            return UnavailableOutcome(res.Error.Message);
        }

        var rows = res.Value;
        if (yesterdayOnly)
        {
            var y = rows.Count > 0 ? rows[0] : null;
            if (y is null)
            {
                var emptyText = $"No attendance record was recorded for yesterday (**{from:dd MMM yyyy}**).";
                return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { Date = from.ToString("yyyy-MM-dd", Inv), Found = false }), emptyText);
            }

            var ci = y.FirstCheckInUtc is { } ciUtc ? IndiaTime.Format(ciUtc, "hh:mm tt") + " IST" : "Not recorded";
            var co = y.LastCheckOutUtc is { } coUtc ? IndiaTime.Format(coUtc, "hh:mm tt") + " IST" : "Not recorded";
            var text =
                $"Here is your attendance summary for yesterday (**{y.Date:dd MMM yyyy}**):\n\n" +
                $"- **Check-in:** {ci}\n" +
                $"- **Check-out:** {co}\n" +
                $"- **Working duration:** {FormatMinutes(y.WorkedMinutes)}\n" +
                $"- **Status:** {y.Status}";
            var yJson = JsonSerializer.Serialize(new
            {
                Date = y.Date.ToString("yyyy-MM-dd", Inv),
                Status = y.Status.ToString(),
                CheckInIst = ci,
                CheckOutIst = co,
                WorkingDuration = FormatMinutes(y.WorkedMinutes),
                y.LateMinutes,
                y.HasRiskFlags,
            });
            return new AssistantToolOutcome(true, yJson, text);
        }

        if (isMissingPunchQuery)
        {
            var incomplete = rows.Where(r => r.Status == AttendanceStatus.Incomplete || r.HasRiskFlags).ToList();
            var sb = new StringBuilder();
            if (incomplete.Count == 0)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"You have **no incomplete or flagged attendance records** in the last {clamped} days.");
            }
            else
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"You have **{incomplete.Count}** attendance record(s) marked Incomplete or flagged in the last {clamped} days:");
                sb.AppendLine();
                foreach (var r in incomplete.Take(10))
                {
                    var ci = r.FirstCheckInUtc is { } u ? IndiaTime.Format(u, "hh:mm tt") + " IST" : "Not recorded";
                    var co = r.LastCheckOutUtc is { } u2 ? IndiaTime.Format(u2, "hh:mm tt") + " IST" : "Not recorded";
                    sb.AppendLine(CultureInfo.InvariantCulture, $"- **{r.Date:dd MMM yyyy}** · Status: {r.Status} · In: {ci} · Out: {co}");
                }
            }

            sb.AppendLine();
            sb.AppendLine("**Regularization guidance:**");
            sb.AppendLine("- Forgotten punch-outs are closed automatically at midnight IST and marked **Incomplete** without inventing a punch-out time.");
            sb.Append("- Self-service attendance regularization submission is not yet available as a form in this portal. Please contact your **Reporting Manager** or **HR** (or message them in **Teams**) to review and handle missed punches.");

            var mJson = JsonSerializer.Serialize(new
            {
                DaysChecked = clamped,
                IncompleteCount = incomplete.Count,
                Records = incomplete.Take(10).Select(r => new { Date = r.Date.ToString("yyyy-MM-dd", Inv), Status = r.Status.ToString(), r.HasRiskFlags }),
                SelfServiceRegularizationSupported = false,
            });
            return new AssistantToolOutcome(true, mJson, sb.ToString().TrimEnd());
        }

        if (rows.Count == 0)
        {
            return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { Count = 0 }), $"No attendance records found between {from:dd MMM yyyy} and {to:dd MMM yyyy}.");
        }

        var hsb = new StringBuilder();
        hsb.AppendLine(CultureInfo.InvariantCulture, $"Your recent attendance records (**{from:dd MMM}** – **{to:dd MMM yyyy}**):");
        hsb.AppendLine();
        hsb.AppendLine("| Date | Status | Check-in | Check-out | Worked |");
        hsb.AppendLine("|---|---|---|---|---|");
        foreach (var r in rows.Take(10))
        {
            var ci = r.FirstCheckInUtc is { } u1 ? IndiaTime.Format(u1, "hh:mm tt") : "—";
            var co = r.LastCheckOutUtc is { } u2 ? IndiaTime.Format(u2, "hh:mm tt") : "—";
            hsb.AppendLine(CultureInfo.InvariantCulture, $"| {r.Date:dd MMM} | {r.Status} | {ci} | {co} | {FormatMinutes(r.WorkedMinutes)} |");
        }

        var hJson = JsonSerializer.Serialize(rows.Take(15).Select(r => new
        {
            Date = r.Date.ToString("yyyy-MM-dd", Inv),
            Status = r.Status.ToString(),
            CheckInIst = r.FirstCheckInUtc is { } u1 ? IndiaTime.Format(u1, "hh:mm tt") + " IST" : "Not recorded",
            CheckOutIst = r.LastCheckOutUtc is { } u2 ? IndiaTime.Format(u2, "hh:mm tt") + " IST" : "Not recorded",
            Worked = FormatMinutes(r.WorkedMinutes),
        }));
        return new AssistantToolOutcome(true, hJson, hsb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetMyMonthlyAttendanceAsync(IReadOnlySet<string> permissions, int? year, int? month, CancellationToken ct)
    {
        if (!currentUser.EmployeeId.HasValue || !permissions.Contains(Permissions.Attendance.Mark))
        {
            return DeniedOutcome();
        }

        var today = TodayIst();
        var targetYear = year ?? today.Year;
        var targetMonth = month ?? today.Month;
        var res = await attendanceService.GetMyMonthAsync(targetYear, targetMonth, ct);
        if (res.IsFailure)
        {
            return UnavailableOutcome(res.Error.Message);
        }

        var m = res.Value;
        var monthName = Inv.DateTimeFormat.GetMonthName(m.Month);
        var incompleteDates = m.Days.Where(d => d.Status == AttendanceStatus.Incomplete).Select(d => d.Date.ToString("dd MMM", Inv)).ToList();

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Your attendance summary for **{monthName} {m.Year}**:");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Present:** {m.Present} day(s)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Late:** {m.Late} day(s)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Half day:** {m.HalfDay} day(s)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Field duty:** {m.FieldDuty} day(s)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Absent:** {m.Absent} day(s)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Incomplete:** {m.Incomplete} day(s)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Weekly off:** {m.WeeklyOff} day(s)");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Total worked time:** {FormatMinutes(m.TotalWorkedMinutes)}");
        if (incompleteDates.Count > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Incomplete dates:** {string.Join(", ", incompleteDates)}");
        }

        var json = JsonSerializer.Serialize(new
        {
            m.Year,
            Month = monthName,
            m.Present,
            m.Late,
            m.HalfDay,
            m.FieldDuty,
            m.Absent,
            m.Incomplete,
            m.WeeklyOff,
            TotalWorked = FormatMinutes(m.TotalWorkedMinutes),
            IncompleteDates = incompleteDates,
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetMyFieldVisitsAsync(IReadOnlySet<string> permissions, bool includeHistory, CancellationToken ct)
    {
        if (!currentUser.EmployeeId.HasValue || !permissions.Contains(Permissions.Field.Perform))
        {
            return DeniedOutcome();
        }

        var res = await fieldService.ListMineAsync(includeHistory, ct);
        if (res.IsFailure)
        {
            return UnavailableOutcome(res.Error.Message);
        }

        var list = res.Value;
        if (list.Count == 0)
        {
            return new AssistantToolOutcome(true, "[]", "You have no active or upcoming field assignments.");
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"You have **{list.Count}** field assignment(s):");
        sb.AppendLine();
        foreach (var f in list.Take(8))
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **{f.DestinationName}** ({f.ExpectedDate:dd MMM yyyy}) · Status: **{f.Status}** · Purpose: {f.Purpose}");
        }

        var json = JsonSerializer.Serialize(list.Take(10).Select(f => new
        {
            f.DestinationName,
            ExpectedDate = f.ExpectedDate.ToString("yyyy-MM-dd", Inv),
            Status = f.Status.ToString(),
            f.Purpose,
            VisitCheckedInIst = f.Visit?.CheckInUtc is { } ci ? IndiaTime.Format(ci, "dd MMM hh:mm tt") + " IST" : null,
            VisitCheckedOutIst = f.Visit?.CheckOutUtc is { } co ? IndiaTime.Format(co, "dd MMM hh:mm tt") + " IST" : null,
        }));
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    // ---------------------------------------------------------------- leave

    private async Task<AssistantToolOutcome> GetMyLeaveBalanceAsync(IReadOnlySet<string> permissions, int? year, CancellationToken ct)
    {
        if (!currentUser.EmployeeId.HasValue || !permissions.Contains(Permissions.Leave.Apply))
        {
            return DeniedOutcome();
        }

        var targetYear = year ?? TodayIst().Year;
        var res = await leaveBalanceService.GetSummaryAsync(null, targetYear, ct);
        if (res.IsFailure)
        {
            return UnavailableOutcome(res.Error.Message);
        }

        var b = res.Value;
        if (b.Balances.Count == 0)
        {
            return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { b.Year, Balances = Array.Empty<object>() }),
                $"No balance-tracked leave types are configured for **{b.Year}** yet.");
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Your leave balance for **{b.Year}** (Remaining total: **{b.TotalRemaining:0.#} day(s)**):");
        sb.AppendLine();
        sb.AppendLine("| Leave Type | Allocated | Used | Pending | Remaining |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var item in b.Balances)
        {
            sb.AppendLine(CultureInfo.InvariantCulture,
                $"| {item.LeaveTypeName} ({item.LeaveTypeCode}) | {item.TotalAllocated:0.#} | {item.Used:0.#} | {item.Pending:0.#} | **{item.Remaining:0.#}** |");
        }
        if (b.UnpaidDaysTaken > 0)
        {
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Unpaid days taken:** {b.UnpaidDaysTaken:0.#}");
        }

        var json = JsonSerializer.Serialize(new
        {
            b.Year,
            b.TotalAllocated,
            b.TotalUsed,
            b.TotalPending,
            b.TotalRemaining,
            b.UnpaidDaysTaken,
            Balances = b.Balances.Select(x => new { x.LeaveTypeCode, x.LeaveTypeName, x.TotalAllocated, x.Used, x.Pending, x.Remaining }),
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetMyLeaveRequestsAsync(IReadOnlySet<string> permissions, string? statusText, CancellationToken ct)
    {
        if (!currentUser.EmployeeId.HasValue || !permissions.Contains(Permissions.Leave.Apply))
        {
            return DeniedOutcome();
        }

        LeaveStatus? statusFilter = Enum.TryParse<LeaveStatus>(statusText, ignoreCase: true, out var parsed) ? parsed : null;
        var res = await leaveApplicationService.ListMineAsync(statusFilter, year: null, page: 1, pageSize: 15, ct);
        if (res.IsFailure)
        {
            return UnavailableOutcome(res.Error.Message);
        }

        var items = res.Value.Items;
        if (items.Count == 0)
        {
            var label = statusFilter.HasValue ? statusFilter.Value.ToString().ToLowerInvariant() + " " : string.Empty;
            return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { Total = 0 }), $"You have no {label}leave requests.");
        }

        // Load top 3 details so reason / decision remarks / approver tier can be shown accurately.
        var details = new Dictionary<int, LeaveApplicationDetailDto>();
        foreach (var item in items.Take(3))
        {
            var d = await leaveApplicationService.GetAsync(item.Id, ct);
            if (d.IsSuccess)
            {
                details[item.Id] = d.Value;
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"You have **{res.Value.TotalCount}** {(statusFilter.HasValue ? statusFilter.Value.ToString().ToLowerInvariant() + " " : string.Empty)}leave request(s):");
        sb.AppendLine();
        foreach (var item in items.Take(6))
        {
            var dates = item.StartDate == item.EndDate
                ? $"{item.StartDate:dd MMM yyyy}"
                : $"{item.StartDate:dd MMM} – {item.EndDate:dd MMM yyyy}";
            var approver = item.RouteTier == LeaveRouteTier.Escalated ? "Super Admin" : "HR";
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **{item.ApplicationNumber}** · {item.LeaveTypeName} · {dates} ({item.ChargeableDays:0.#} day(s)) · Status: **{item.Status}** · Approver tier: {approver}");
            if (details.TryGetValue(item.Id, out var det))
            {
                if (!string.IsNullOrWhiteSpace(det.Reason))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  - Reason: {det.Reason}");
                }
                if (!string.IsNullOrWhiteSpace(det.DecisionRemarks))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"  - Decision remarks: {det.DecisionRemarks}");
                }
            }
        }
        sb.AppendLine();
        sb.Append("You can view full details or withdraw pending requests in **My leave history** (`/Leave/History`).");

        var json = JsonSerializer.Serialize(new
        {
            res.Value.TotalCount,
            Requests = items.Take(8).Select(i => new
            {
                i.ApplicationNumber,
                i.LeaveTypeName,
                StartDate = i.StartDate.ToString("yyyy-MM-dd", Inv),
                EndDate = i.EndDate.ToString("yyyy-MM-dd", Inv),
                i.ChargeableDays,
                Status = i.Status.ToString(),
                ApproverTier = i.RouteTier == LeaveRouteTier.Escalated ? "Super Admin" : "HR",
                Reason = details.TryGetValue(i.Id, out var det) ? det.Reason : null,
                DecisionRemarks = details.TryGetValue(i.Id, out var det2) ? det2.DecisionRemarks : null,
            }),
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetLeavePolicyAndHolidaysAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        var canApply = currentUser.EmployeeId.HasValue && permissions.Contains(Permissions.Leave.Apply);
        var canCal = permissions.Contains(Permissions.Leave.ViewCalendar);
        if (!canApply && !canCal)
        {
            return DeniedOutcome();
        }

        var today = TodayIst();
        var sb = new StringBuilder();
        var payload = new Dictionary<string, object?>();

        if (canApply && currentUser.EmployeeId is { } empId)
        {
            var types = await GetCachedLeaveTypesAsync(ct);

            var policyId = await db.EmployeeLeavePolicies.AsNoTracking()
                .Where(a => a.EmployeeId == empId && a.EffectiveFrom <= today && (a.EffectiveTo == null || a.EffectiveTo >= today))
                .OrderByDescending(a => a.EffectiveFrom).Select(a => (int?)a.LeavePolicyId).FirstOrDefaultAsync(ct)
                ?? await db.LeavePolicies.AsNoTracking().Where(p => p.IsDefault && p.IsActive).Select(p => (int?)p.Id).FirstOrDefaultAsync(ct);

            var policyName = policyId.HasValue
                ? await db.LeavePolicies.AsNoTracking().Where(p => p.Id == policyId.Value).Select(p => p.Name).FirstOrDefaultAsync(ct)
                : null;
            var entitlements = policyId.HasValue
                ? await (from e in db.LeavePolicyEntitlements.AsNoTracking()
                         join t in db.LeaveTypes.AsNoTracking() on e.LeaveTypeId equals t.Id
                         where e.LeavePolicyId == policyId.Value && t.IsActive
                         orderby t.DisplayOrder, t.Name
                         select new { t.Name, t.Code, e.AnnualDays, e.AccrualMethod, e.MaxCarryForwardDays }).ToListAsync(ct)
                : [];

            sb.AppendLine(CultureInfo.InvariantCulture, $"**Configured Leave Rules**{(policyName is not null ? $" (Policy: {policyName})" : string.Empty)}:");
            sb.AppendLine();
            foreach (var t in types)
            {
                var ent = entitlements.FirstOrDefault(e => e.Code == t.Code);
                var entPart = ent is not null ? $" · {ent.AnnualDays:0.#} day(s)/yr ({ent.AccrualMethod}, carry forward max {ent.MaxCarryForwardDays:0.#})" : string.Empty;
                var noticePart = t.Rules.MinNoticeDays > 0 ? $" · Min notice: {t.Rules.MinNoticeDays}d" : string.Empty;
                var docPart = t.Rules.RequiresAttachment ? " · Document required"
                    : t.Rules.AttachmentRequiredAfterDays is { } ad ? $" · Document required > {ad}d" : string.Empty;
                sb.AppendLine(CultureInfo.InvariantCulture, $"- **{t.Name} ({t.Code})**: {(t.Rules.IsPaid ? "Paid" : "Unpaid")}{entPart}{noticePart}{docPart}");
            }

            payload["PolicyName"] = policyName;
            payload["LeaveTypes"] = types.Select(t => new
            {
                t.Code,
                t.Name,
                t.Rules.IsPaid,
                t.Rules.AllowHalfDay,
                t.Rules.MinNoticeDays,
                t.Rules.MaxBackdatedDays,
                t.Rules.RequiresAttachment,
                t.Rules.AttachmentRequiredAfterDays,
            });
        }

        if (canCal)
        {
            var allHolidays = await GetCachedHolidaysAsync(today.Year, ct);
            var upcoming = allHolidays.Where(h => h.Date >= today).Take(6).ToList();
            if (upcoming.Count > 0)
            {
                if (sb.Length > 0) { sb.AppendLine(); }
                sb.AppendLine(CultureInfo.InvariantCulture, $"**Upcoming Holidays ({today.Year}):**");
                foreach (var h in upcoming)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"- **{h.Date:dd MMM yyyy}** ({h.DayName}) — {h.Name}{(h.IsOptional ? " *(Optional)*" : string.Empty)}");
                }
            }
            payload["UpcomingHolidays"] = upcoming.Select(h => new { Date = h.Date.ToString("yyyy-MM-dd", Inv), h.DayName, h.Name, h.IsOptional });
        }

        return new AssistantToolOutcome(true, JsonSerializer.Serialize(payload), sb.ToString().TrimEnd());
    }

    // ---------------------------------------------------------------- projects & tasks

    private async Task<AssistantToolOutcome> GetMyProjectsAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (!currentUser.EmployeeId.HasValue || (!permissions.Contains(Permissions.Projects.View) && !permissions.Contains(Permissions.Projects.UpdateOwnTasks)))
        {
            return DeniedOutcome();
        }

        var list = await projectService.ListAsync(new ProjectFilter(null, null, null, IncludeArchived: false, MineOnly: true, Page: 1, PageSize: 20), ct);
        if (list.Items.Count == 0)
        {
            return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { TotalCount = 0 }), "You are not currently assigned to any active projects.");
        }

        var details = new List<ProjectDetailDto>();
        foreach (var item in list.Items.Take(5))
        {
            var d = await projectService.GetAsync(item.Id, ct);
            if (d.IsSuccess)
            {
                details.Add(d.Value);
            }
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"You are assigned to **{list.TotalCount}** active project(s):");
        sb.AppendLine();
        foreach (var p in list.Items.Take(8))
        {
            var det = details.FirstOrDefault(x => x.Id == p.Id);
            var prog = det?.Tasks.ProgressPercent is { } pct ? $"{pct}%" : "N/A";
            var taskPart = det is not null ? $" · Tasks: {det.Tasks.Completed}/{det.Tasks.Total} completed ({det.Tasks.Open} open)" : string.Empty;
            var due = p.ExpectedEndDate is { } ed ? $" · Target: {ed:dd MMM yyyy}" : string.Empty;
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **{p.Code} — {p.Name}** · Status: **{ProjectLabels.Of(p.Status)}** · Progress: {prog}{taskPart}{due}");
        }

        var json = JsonSerializer.Serialize(new
        {
            list.TotalCount,
            Projects = list.Items.Take(8).Select(p =>
            {
                var det = details.FirstOrDefault(x => x.Id == p.Id);
                return new
                {
                    p.Code,
                    p.Name,
                    Status = ProjectLabels.Of(p.Status),
                    ProgressPercent = det?.Tasks.ProgressPercent,
                    OpenTasks = det?.Tasks.Open,
                    CompletedTasks = det?.Tasks.Completed,
                    Manager = p.ManagerName,
                    ExpectedEndDate = p.ExpectedEndDate?.ToString("yyyy-MM-dd", Inv),
                };
            }),
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetMyTasksAsync(IReadOnlySet<string> permissions, bool openOnly, bool overdueOnly, CancellationToken ct)
    {
        if (currentUser.EmployeeId is not { } me || (!permissions.Contains(Permissions.Projects.View) && !permissions.Contains(Permissions.Projects.UpdateOwnTasks)))
        {
            return DeniedOutcome();
        }

        var res = await projectTaskService.ListAsync(new TaskFilter(AssigneeId: me, OpenOnly: openOnly, OverdueOnly: overdueOnly, Page: 1, PageSize: 25), ct);
        if (res.Items.Count == 0)
        {
            var msg = overdueOnly ? "You have no overdue tasks." : openOnly ? "You have no pending tasks assigned to you." : "No tasks are assigned to you.";
            return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { TotalCount = 0 }), msg);
        }

        var myWork = permissions.Contains(Permissions.Projects.UpdateOwnTasks)
            ? await workUpdateService.GetMyWorkAsync(ct)
            : null;

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"You have **{res.TotalCount}** {(overdueOnly ? "overdue " : openOnly ? "pending " : string.Empty)}task(s):");
        sb.AppendLine();
        sb.AppendLine("| Task | Project | Status | Progress | Deadline |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var t in res.Items.Take(10))
        {
            var due = t.DueDate is { } d ? d.ToString("dd MMM yyyy", Inv) + (t.IsOverdue ? " *(Overdue)*" : string.Empty) : "No due date";
            sb.AppendLine(CultureInfo.InvariantCulture, $"| **{t.Key}** {t.Title} | {t.ProjectCode} | {ProjectLabels.Of(t.Status)} | {t.ProgressPercent}% | {due} |");
        }

        if (myWork is not null && myWork.HoursThisWeek > 0)
        {
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"Self-reported work updates: **{myWork.HoursToday:0.##}h** today · **{myWork.HoursThisWeek:0.##}h** this week.");
        }

        var json = JsonSerializer.Serialize(new
        {
            res.TotalCount,
            Tasks = res.Items.Take(12).Select(t => new
            {
                t.Key,
                t.Title,
                t.ProjectCode,
                t.ModuleName,
                Status = ProjectLabels.Of(t.Status),
                Priority = t.Priority.ToString(),
                t.ProgressPercent,
                DueDate = t.DueDate?.ToString("yyyy-MM-dd", Inv),
                t.IsOverdue,
                t.BlockedReason,
            }),
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetMyTaskDependenciesAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (currentUser.EmployeeId is not { } me || (!permissions.Contains(Permissions.Projects.View) && !permissions.Contains(Permissions.Projects.UpdateOwnTasks)))
        {
            return DeniedOutcome();
        }

        var tasks = await projectTaskService.ListAsync(new TaskFilter(AssigneeId: me, OpenOnly: true, Page: 1, PageSize: 15), ct);
        if (tasks.Items.Count == 0)
        {
            return new AssistantToolOutcome(true, "[]", "You have no open tasks with dependencies.");
        }

        var itemsWithDeps = new List<(TaskListItem Task, ItemDependenciesDto Deps)>();
        foreach (var t in tasks.Items.Take(8))
        {
            var depRes = await dependencyService.ForTaskAsync(t.Id, ct);
            if (depRes.IsSuccess && (depRes.Value.Prerequisites.Count > 0 || depRes.Value.Dependents.Count > 0))
            {
                itemsWithDeps.Add((t, depRes.Value));
            }
        }

        if (itemsWithDeps.Count == 0)
        {
            return new AssistantToolOutcome(true, "[]", "None of your current open tasks have recorded prerequisites or downstream dependents.");
        }

        var sb = new StringBuilder();
        sb.AppendLine("Here are the dependencies for your open tasks:");
        sb.AppendLine();
        foreach (var (task, deps) in itemsWithDeps)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **{task.Key} — {task.Title}** ({ProjectLabels.Of(task.Status)}):");
            foreach (var p in deps.Prerequisites)
            {
                var state = p.IsBlocking ? "Blocking now" : p.PrerequisiteDone ? "Completed" : p.Status.ToString();
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - Waits for: **{p.PrerequisiteLabel}** ({p.PrerequisiteStatus} · {state})");
            }
            foreach (var d in deps.Dependents)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  - Needed by: **{d.DependentLabel}** ({d.DependentStatus})");
            }
        }

        var json = JsonSerializer.Serialize(itemsWithDeps.Select(x => new
        {
            x.Task.Key,
            x.Task.Title,
            Prerequisites = x.Deps.Prerequisites.Select(p => new { p.PrerequisiteLabel, p.PrerequisiteStatus, p.IsBlocking }),
            Dependents = x.Deps.Dependents.Select(d => new { d.DependentLabel, d.DependentStatus }),
        }));
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    // ---------------------------------------------------------------- HR / Manager / Super Admin

    private async Task<AssistantToolOutcome> GetScopedAttendanceSummaryAsync(
        IReadOnlySet<string> permissions,
        string? search,
        bool requireOrgScope,
        CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Dashboard.ViewManagement)
            || (requireOrgScope && !permissions.Contains(Permissions.Attendance.ViewAll))
            || (!permissions.Contains(Permissions.Attendance.ViewAll)
                && !permissions.Contains(Permissions.Attendance.ViewDepartment)
                && !permissions.Contains(Permissions.Attendance.ViewTeam)))
        {
            return DeniedOutcome();
        }

        var sumRes = await dashboardService.GetSummaryAsync(date: null, departmentId: null, ct);
        if (sumRes.IsFailure)
        {
            return DeniedOutcome();
        }

        var s = sumRes.Value;
        var liveRes = await dashboardService.GetLiveActivityAsync(null, new LiveActivityFilter(null, null, null, search), ct);
        var rows = liveRes.IsSuccess ? liveRes.Value : [];

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"**{s.ScopeLabel} Attendance Summary ({s.Date:dd MMM yyyy}):**");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Total employees in scope:** {s.TotalEmployees}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Present (checked in):** {s.Present} (In office now: {s.CurrentlyInOffice}, In field now: {s.CurrentlyInField})");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Late arrivals:** {s.Late}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Not yet checked in:** {s.NotYetCheckedIn}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Absent:** {s.Absent}");
        if (s.OnWeeklyOff > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **On weekly off:** {s.OnWeeklyOff}");
        }
        if (s.FlaggedForReview > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Flagged for review:** {s.FlaggedForReview}");
        }

        var lateList = rows.Where(r => r.LateMinutes > 0).Take(6).ToList();
        if (lateList.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("**Late arrivals today:**");
            foreach (var r in lateList)
            {
                var ci = r.CheckInUtc is { } u ? IndiaTime.Format(u, "hh:mm tt") + " IST" : "—";
                sb.AppendLine(CultureInfo.InvariantCulture, $"- **{r.EmployeeName}** ({r.Department}) — In: {ci} ({r.LateMinutes}m late)");
            }
        }

        var json = JsonSerializer.Serialize(new
        {
            s.ScopeLabel,
            Date = s.Date.ToString("yyyy-MM-dd", Inv),
            s.TotalEmployees,
            s.Present,
            s.Late,
            s.Absent,
            s.NotYetCheckedIn,
            s.CurrentlyInOffice,
            s.CurrentlyInField,
            s.OnWeeklyOff,
            s.FlaggedForReview,
            LateEmployees = lateList.Select(r => new { r.EmployeeCode, r.EmployeeName, r.Department, r.LateMinutes }),
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetScopedDepartmentAttendanceAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Dashboard.ViewManagement)
            || (!permissions.Contains(Permissions.Attendance.ViewAll)
                && !permissions.Contains(Permissions.Attendance.ViewDepartment)
                && !permissions.Contains(Permissions.Attendance.ViewTeam)))
        {
            return DeniedOutcome();
        }

        var res = await dashboardService.GetDepartmentStatsAsync(date: null, ct);
        if (res.IsFailure)
        {
            return DeniedOutcome();
        }

        var depts = res.Value;
        if (depts.Count == 0)
        {
            return new AssistantToolOutcome(true, "[]", "No department attendance records are available in your scope for today.");
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"**Department-wise Attendance Summary ({TodayIst():dd MMM yyyy}):**");
        sb.AppendLine();
        sb.AppendLine("| Department | Total | Present | Late | Absent |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var d in depts)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"| {d.Department} | {d.Total} | {d.Present} | {d.Late} | {d.Absent} |");
        }

        return new AssistantToolOutcome(true, JsonSerializer.Serialize(depts), sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetScopedMissingAttendanceAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Dashboard.ViewManagement)
            || (!permissions.Contains(Permissions.Attendance.ViewAll)
                && !permissions.Contains(Permissions.Attendance.ViewDepartment)
                && !permissions.Contains(Permissions.Attendance.ViewTeam)))
        {
            return DeniedOutcome();
        }

        var today = TodayIst();
        var liveRes = await dashboardService.GetLiveActivityAsync(today, new LiveActivityFilter(null, null, null, null), ct);
        if (liveRes.IsFailure)
        {
            return DeniedOutcome();
        }

        var missing = liveRes.Value
            .Where(r => r.Status is "NotCheckedIn" or "Absent" or "Incomplete")
            .ToList();

        // Also check recent Incomplete records (missed check-outs) in the last 7 days within scope.
        var scope = await dataScope.GetAttendanceScopeAsync(ct);
        var scopedIds = dataScope.Apply(db.Employees.AsNoTracking(), scope).Select(e => e.Id);
        var incompleteRecent = await (from r in db.AttendanceRecords.AsNoTracking()
                                      join e in db.Employees.AsNoTracking() on r.EmployeeId equals e.Id
                                      where scopedIds.Contains(r.EmployeeId)
                                            && r.AttendanceDate >= today.AddDays(-7)
                                            && r.Status == AttendanceStatus.Incomplete
                                      orderby r.AttendanceDate descending
                                      select new { e.EmployeeCode, Name = e.FirstName + " " + e.LastName, r.AttendanceDate, r.FirstCheckInUtc })
            .Take(10)
            .ToListAsync(ct);

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"**Missing / Incomplete Attendance ({today:dd MMM yyyy}):**");
        sb.AppendLine();
        if (missing.Count == 0 && incompleteRecent.Count == 0)
        {
            sb.Append("No employees with missing or incomplete attendance were found in your scope.");
        }
        else
        {
            if (missing.Count > 0)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"Today (**{missing.Count}** employee(s) not checked in / absent / incomplete):");
                foreach (var r in missing.Take(12))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"- **{r.EmployeeName}** ({r.EmployeeCode}, {r.Department}) — {r.Status}");
                }
            }

            if (incompleteRecent.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("**Recent Incomplete (missed punch-out in last 7 days):**");
                foreach (var inc in incompleteRecent)
                {
                    var ci = inc.FirstCheckInUtc is { } u ? IndiaTime.Format(u, "hh:mm tt") + " IST" : "—";
                    sb.AppendLine(CultureInfo.InvariantCulture, $"- **{inc.Name.Trim()}** ({inc.EmployeeCode}) on {inc.AttendanceDate:dd MMM yyyy} (Checked in {ci})");
                }
            }
        }

        var json = JsonSerializer.Serialize(new
        {
            TodayMissingCount = missing.Count,
            TodayMissing = missing.Take(15).Select(r => new { r.EmployeeCode, r.EmployeeName, r.Department, r.Status }),
            RecentIncomplete = incompleteRecent.Select(i => new { i.EmployeeCode, Name = i.Name.Trim(), Date = i.AttendanceDate.ToString("yyyy-MM-dd", Inv) }),
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetScopedMonthlyAttendanceAsync(
        IReadOnlySet<string> permissions,
        int? year,
        int? month,
        bool requireOrgScope,
        CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Dashboard.ViewManagement)
            || (requireOrgScope && !permissions.Contains(Permissions.Attendance.ViewAll))
            || (!permissions.Contains(Permissions.Attendance.ViewAll)
                && !permissions.Contains(Permissions.Attendance.ViewDepartment)
                && !permissions.Contains(Permissions.Attendance.ViewTeam)))
        {
            return DeniedOutcome();
        }

        var today = TodayIst();
        var targetYear = year ?? today.Year;
        var targetMonth = month ?? today.Month;
        var from = new DateOnly(targetYear, targetMonth, 1);
        var to = from.AddMonths(1).AddDays(-1);
        if (to > today) { to = today; }

        var scope = await dataScope.GetAttendanceScopeAsync(ct);
        var scopedEmployees = dataScope.Apply(db.Employees.AsNoTracking(), scope);
        var totalEmployees = await scopedEmployees.CountAsync(e => e.Status != EmploymentStatus.Exited, ct);
        var ids = scopedEmployees.Select(e => e.Id);

        var counts = await db.AttendanceRecords.AsNoTracking()
            .Where(r => ids.Contains(r.EmployeeId) && r.AttendanceDate >= from && r.AttendanceDate <= to)
            .GroupBy(r => r.Status)
            .Select(g => new { g.Key, Count = g.Count(), Minutes = g.Sum(x => x.WorkedMinutes) })
            .ToListAsync(ct);

        int CountOf(AttendanceStatus s) => counts.Where(c => c.Key == s).Sum(c => c.Count);
        var totalMinutes = counts.Sum(c => c.Minutes);
        var monthName = Inv.DateTimeFormat.GetMonthName(targetMonth);
        var scopeLabel = scope.Level == DataScopeLevel.Organization ? "Organization" : scope.Level == DataScopeLevel.Department ? "Department" : "Team";

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"**{scopeLabel} Monthly Attendance Summary — {monthName} {targetYear}:**");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Active employees in scope:** {totalEmployees}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Present records:** {CountOf(AttendanceStatus.Present)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Late records:** {CountOf(AttendanceStatus.Late)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Half-day records:** {CountOf(AttendanceStatus.HalfDay)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Field duty records:** {CountOf(AttendanceStatus.FieldDuty)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Absent records:** {CountOf(AttendanceStatus.Absent)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Incomplete records:** {CountOf(AttendanceStatus.Incomplete)}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Total logged working hours:** {FormatMinutes(totalMinutes)}");

        var json = JsonSerializer.Serialize(new
        {
            Scope = scopeLabel,
            Year = targetYear,
            Month = monthName,
            TotalEmployees = totalEmployees,
            Present = CountOf(AttendanceStatus.Present),
            Late = CountOf(AttendanceStatus.Late),
            HalfDay = CountOf(AttendanceStatus.HalfDay),
            FieldDuty = CountOf(AttendanceStatus.FieldDuty),
            Absent = CountOf(AttendanceStatus.Absent),
            Incomplete = CountOf(AttendanceStatus.Incomplete),
            TotalWorked = FormatMinutes(totalMinutes),
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> SearchEmployeeAttendanceAsync(IReadOnlySet<string> permissions, string? search, CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Dashboard.ViewManagement)
            || (!permissions.Contains(Permissions.Attendance.ViewAll)
                && !permissions.Contains(Permissions.Attendance.ViewDepartment)
                && !permissions.Contains(Permissions.Attendance.ViewTeam)))
        {
            return DeniedOutcome();
        }

        if (string.IsNullOrWhiteSpace(search))
        {
            return await GetScopedAttendanceSummaryAsync(permissions, null, requireOrgScope: false, ct);
        }

        var live = await dashboardService.GetLiveActivityAsync(null, new LiveActivityFilter(null, null, null, search.Trim()), ct);
        if (live.IsFailure)
        {
            return DeniedOutcome();
        }

        if (live.Value.Count == 0)
        {
            return new AssistantToolOutcome(true, "[]", $"No employee matching **\"{search.Trim()}\"** was found within your authorized scope.");
        }

        var today = TodayIst();
        var first = live.Value[0];
        var detail = await attendanceService.GetEmployeeAttendanceAsync(first.EmployeeId, today.AddDays(-7), today, ct);

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Attendance for **{first.EmployeeName}** ({first.EmployeeCode}, {first.Department}):");
        sb.AppendLine();
        var ci = first.CheckInUtc is { } u1 ? IndiaTime.Format(u1, "hh:mm tt") + " IST" : "Not recorded";
        var co = first.CheckOutUtc is { } u2 ? IndiaTime.Format(u2, "hh:mm tt") + " IST" : "Not recorded";
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Today ({today:dd MMM yyyy}):** {first.Status} · In: {ci} · Out: {co} · Worked: {FormatMinutes(first.WorkedMinutes)}");
        if (detail.IsSuccess && detail.Value.Days.Count > 0)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Last 7 days recorded:** {detail.Value.Days.Count} day(s) · Worked: {FormatMinutes(detail.Value.Days.Sum(d => d.WorkedMinutes))}");
        }

        return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { Today = first, RecentDays = detail.IsSuccess ? detail.Value.Days.Count : 0 }), sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetScopedLeaveRequestsAsync(
        IReadOnlySet<string> permissions,
        string? search,
        string? statusText,
        bool pendingOnly,
        CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Leave.ViewAll)
            && !permissions.Contains(Permissions.Leave.ApproveStandard)
            && !permissions.Contains(Permissions.Leave.ApproveEscalated))
        {
            return DeniedOutcome();
        }

        var summaryRes = await leaveApprovalService.GetSummaryAsync(ct);
        LeaveStatus? statusFilter = Enum.TryParse<LeaveStatus>(statusText, ignoreCase: true, out var parsed) ? parsed : null;
        var listRes = await leaveApprovalService.SearchAsync(
            new LeaveApplicationFilter(Search: search, Status: statusFilter, PendingForMeOnly: pendingOnly && string.IsNullOrWhiteSpace(search), Page: 1, PageSize: 12),
            ct);

        if (listRes.IsFailure)
        {
            return DeniedOutcome();
        }

        var items = listRes.Value.Items;
        var sb = new StringBuilder();
        if (summaryRes.IsSuccess)
        {
            var s = summaryRes.Value;
            sb.AppendLine("**Leave Approvals & Queue Summary:**");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Pending:** {s.Pending} (Awaiting your tier: {s.PendingForMe}) · **Approved:** {s.Approved} · **Rejected:** {s.Rejected} · **On leave today:** {s.OnLeaveToday}");
            sb.AppendLine();
        }

        if (items.Count == 0)
        {
            sb.Append("No matching leave applications were found.");
        }
        else
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"Showing **{items.Count}** of **{listRes.Value.TotalCount}** matching application(s):");
            sb.AppendLine();
            foreach (var a in items.Take(8))
            {
                var dates = a.StartDate == a.EndDate ? $"{a.StartDate:dd MMM yyyy}" : $"{a.StartDate:dd MMM} – {a.EndDate:dd MMM yyyy}";
                var tier = a.RouteTier == LeaveRouteTier.Escalated ? "Super Admin" : "HR";
                sb.AppendLine(CultureInfo.InvariantCulture, $"- **{a.ApplicationNumber}** · {a.EmployeeName} ({a.Department}) · {a.LeaveTypeName} · {dates} ({a.ChargeableDays:0.#}d) · **{a.Status}** ({tier})");
            }
        }

        var json = JsonSerializer.Serialize(new
        {
            Summary = summaryRes.IsSuccess ? summaryRes.Value : null,
            TotalCount = listRes.Value.TotalCount,
            Applications = items.Take(10),
        });
        return new AssistantToolOutcome(true, json, sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetDepartmentLeaveSummaryAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Leave.ViewReports))
        {
            return DeniedOutcome();
        }

        var today = TodayIst();
        var from = new DateOnly(today.Year, today.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);
        var res = await leaveReportService.RunAsync(LeaveReportKind.DepartmentSummary, new LeaveReportFilter(From: from, To: to), ct);
        if (res.IsFailure)
        {
            return DeniedOutcome();
        }

        var table = res.Value;
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"**Department-wise Leave Summary ({from:dd MMM} – {to:dd MMM yyyy}):**");
        sb.AppendLine();
        if (table.Rows.Count == 0)
        {
            sb.Append("No pending or approved leave days recorded for this period.");
        }
        else
        {
            sb.AppendLine("| Department | Leave Type | Approved Days | Pending Days | Employees |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var row in table.Rows.Take(15))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"| {row[0]} | {row[1]} | {row[2]} | {row[3]} | {row[4]} |");
            }
        }

        return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { table.Title, table.Rows }), sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> SearchEmployeesAndWorkforceAsync(
        IReadOnlySet<string> permissions,
        string? search,
        bool includeWorkforceSummary,
        CancellationToken ct)
    {
        var canEmp = permissions.Contains(Permissions.Employees.View) || permissions.Contains(Permissions.Employees.Manage);
        var canOrg = permissions.Contains(Permissions.Organization.View);
        var canAttAll = permissions.Contains(Permissions.Dashboard.ViewManagement) && permissions.Contains(Permissions.Attendance.ViewAll);

        if (!canEmp && !(includeWorkforceSummary && (canOrg || canAttAll)))
        {
            return DeniedOutcome();
        }

        var sb = new StringBuilder();
        var payload = new Dictionary<string, object?>();

        if (includeWorkforceSummary && canOrg)
        {
            var depts = await GetCachedDepartmentsAsync(ct);
            var activeDepts = depts.Where(d => d.IsActive).ToList();
            sb.AppendLine(CultureInfo.InvariantCulture, $"**Department-wise Workforce Statistics** ({activeDepts.Sum(d => d.EmployeeCount)} active employees across {activeDepts.Count} department(s)):");
            sb.AppendLine();
            sb.AppendLine("| Department | Code | Branch | Active Employees |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var d in activeDepts)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"| {d.Name} | {d.Code} | {d.BranchName ?? "—"} | {d.EmployeeCount} |");
            }
            payload["Departments"] = activeDepts;
        }
        else if (includeWorkforceSummary && canAttAll)
        {
            var deptStats = await dashboardService.GetDepartmentStatsAsync(null, ct);
            if (deptStats.IsSuccess)
            {
                sb.AppendLine("**Department-wise Workforce Statistics:**");
                sb.AppendLine();
                foreach (var d in deptStats.Value)
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"- **{d.Department}**: {d.Total} employees (Today: {d.Present} present, {d.Late} late, {d.Absent} absent)");
                }
                payload["DepartmentStats"] = deptStats.Value;
            }
        }

        if (canEmp && (!includeWorkforceSummary || !string.IsNullOrWhiteSpace(search)))
        {
            var empRes = await employeeService.ListAsync(new EmployeeFilter(Search: search, DepartmentId: null, DesignationId: null, Status: null, Page: 1, PageSize: 12), ct);
            if (empRes.IsFailure)
            {
                if (sb.Length == 0) { return DeniedOutcome(); }
            }
            else
            {
                if (sb.Length > 0) { sb.AppendLine(); }
                if (empRes.Value.Items.Count == 0)
                {
                    sb.Append("No employees matched your search within your authorized scope.");
                }
                else
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"Found **{empRes.Value.TotalCount}** employee(s):");
                    sb.AppendLine();
                    foreach (var e in empRes.Value.Items.Take(10))
                    {
                        sb.AppendLine(CultureInfo.InvariantCulture, $"- **{e.FullName}** ({e.EmployeeCode}) · {e.Department} · {e.Designation} · Status: {e.Status}");
                    }
                }
                payload["Employees"] = empRes.Value.Items.Take(10);
            }
        }

        return new AssistantToolOutcome(true, JsonSerializer.Serialize(payload), sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetScopedProjectProgressAsync(IReadOnlySet<string> permissions, bool requireOrgScope, CancellationToken ct)
    {
        if (requireOrgScope && (!permissions.Contains(Permissions.Projects.ViewReports) || !permissions.Contains(Permissions.Projects.ViewAllEmployeeTasks)))
        {
            return DeniedOutcome();
        }

        if (permissions.Contains(Permissions.Projects.ViewReports))
        {
            var sumRes = await projectMonitoringService.GetSummaryAsync(ct);
            var listRes = await projectMonitoringService.ListProjectsAsync(includeClosed: false, ct);
            if (sumRes.IsFailure || listRes.IsFailure)
            {
                return DeniedOutcome();
            }

            var s = sumRes.Value;
            var projects = listRes.Value;
            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"**Project Progress Summary** (Overall task progress: **{(s.OverallProgress.HasValue ? s.OverallProgress + "%" : "N/A")}**):");
            sb.AppendLine();
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Projects:** {s.Projects.Total} total ({s.Projects.InProgress} in progress, {s.Projects.Blocked} blocked, {s.Projects.Completed} completed)");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- **Tasks:** {s.Tasks.Total} total · {s.Tasks.Completed} completed · {s.Tasks.Open} open · {s.Tasks.Overdue} overdue · {s.Tasks.Blocked} blocked");
            if (projects.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("| Project | Status | Progress | Open / Overdue | Target End |");
                sb.AppendLine("|---|---|---|---|---|");
                foreach (var p in projects.Take(10))
                {
                    var prog = p.Progress is { } pct ? $"{pct}%" : "N/A";
                    var end = p.ExpectedEndDate is { } ed ? ed.ToString("dd MMM yyyy", Inv) + (p.IsOverdue ? " *(Overdue)*" : string.Empty) : "—";
                    sb.AppendLine(CultureInfo.InvariantCulture, $"| **{p.Code}** {p.Name} | {ProjectLabels.Of(p.Status)} | {prog} | {p.Tasks.Open} / {p.Tasks.Overdue} | {end} |");
                }
            }

            return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { Summary = s, Projects = projects.Take(10) }), sb.ToString().TrimEnd());
        }

        if (permissions.Contains(Permissions.Projects.View))
        {
            return await GetMyProjectsAsync(permissions, ct);
        }

        return DeniedOutcome();
    }

    private async Task<AssistantToolOutcome> GetScopedDelayedAndPendingTasksAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Projects.ViewReports) && !permissions.Contains(Permissions.Projects.ViewEmployeeWorkReports))
        {
            return DeniedOutcome();
        }

        var sb = new StringBuilder();
        var payload = new Dictionary<string, object?>();

        var delayedRes = await projectReportService.RunAsync(ProjectReportKind.DelayedTasks, new ProjectReportFilter(), ct);
        if (delayedRes.IsSuccess)
        {
            var rows = delayedRes.Value.Rows;
            sb.AppendLine(CultureInfo.InvariantCulture, $"**Delayed / Overdue Assignments ({rows.Count} total):**");
            sb.AppendLine();
            if (rows.Count == 0)
            {
                sb.AppendLine("- No delayed tasks found in your authorized projects.");
            }
            else
            {
                foreach (var r in rows.Take(8))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"- **{r[2]}** {r[3]} ({r[0]}) · Assignees: {r[4] ?? "Unassigned"} · Due: {r[7]} · {r[9]} day(s) late · {r[11]}");
                }
            }
            payload["DelayedCount"] = rows.Count;
            payload["DelayedSample"] = rows.Take(10);
        }

        if (permissions.Contains(Permissions.Projects.ViewReports))
        {
            var depRes = await dependencyAnalysisService.DashboardAsync(5, ct);
            if (depRes.IsSuccess && (depRes.Value.BlockingDependencies > 0 || depRes.Value.Bottlenecks.Count > 0))
            {
                sb.AppendLine();
                sb.AppendLine(CultureInfo.InvariantCulture, $"**Dependency Bottlenecks ({depRes.Value.BlockingDependencies} currently blocking):**");
                foreach (var b in depRes.Value.Bottlenecks.Take(4))
                {
                    sb.AppendLine(CultureInfo.InvariantCulture, $"- **{b.ProjectCode}**: {b.Bottleneck.Label} blocks {b.Bottleneck.DownstreamCount} downstream item(s)");
                }
                payload["DependencyBottlenecks"] = depRes.Value;
            }
        }

        return new AssistantToolOutcome(true, JsonSerializer.Serialize(payload), sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetScopedPendingTasksAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Projects.ViewReports)
            && !permissions.Contains(Permissions.Projects.ViewEmployeeWorkReports)
            && !permissions.Contains(Permissions.Projects.ManageTasks))
        {
            return permissions.Contains(Permissions.Projects.View) || permissions.Contains(Permissions.Projects.UpdateOwnTasks)
                ? await GetMyTasksAsync(permissions, openOnly: true, overdueOnly: false, ct)
                : DeniedOutcome();
        }

        var res = await projectTaskService.ListAsync(new TaskFilter(OpenOnly: true, Page: 1, PageSize: 20), ct);
        if (res.Items.Count == 0)
        {
            return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { TotalCount = 0 }), "There are no pending tasks in your visible projects.");
        }

        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"There are **{res.TotalCount}** pending task(s) across your visible projects:");
        sb.AppendLine();
        sb.AppendLine("| Task | Project | Assignees | Status | Deadline |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var t in res.Items.Take(10))
        {
            var who = t.Assignees.Count > 0 ? string.Join(", ", t.Assignees) : "Unassigned";
            var due = t.DueDate is { } d ? d.ToString("dd MMM yyyy", Inv) + (t.IsOverdue ? " *(Overdue)*" : string.Empty) : "—";
            sb.AppendLine(CultureInfo.InvariantCulture, $"| **{t.Key}** {t.Title} | {t.ProjectCode} | {who} | {ProjectLabels.Of(t.Status)} | {due} |");
        }

        return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { res.TotalCount, Tasks = res.Items.Take(12) }), sb.ToString().TrimEnd());
    }

    private async Task<AssistantToolOutcome> GetTeamWorkloadSummaryAsync(IReadOnlySet<string> permissions, CancellationToken ct)
    {
        if (!permissions.Contains(Permissions.Projects.ViewEmployeeWorkReports) && !permissions.Contains(Permissions.Projects.ViewAllEmployeeTasks))
        {
            return DeniedOutcome();
        }

        var res = await workloadService.AnalyzeAsync(new WorkloadFilter(), ct);
        if (res.IsFailure)
        {
            return DeniedOutcome();
        }

        var w = res.Value;
        var sb = new StringBuilder();
        sb.AppendLine(CultureInfo.InvariantCulture, $"**Workload & Team Insights** ({w.Employees.Count} employee(s) in scope):");
        sb.AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"- **Excessive pending tasks/hours:** {w.Groups.ExcessivePending} · **Without assignments:** {w.Groups.WithoutAssignments} · **Single-owner modules:** {w.Groups.SingleOwnerModules}");
        if (w.Employees.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("| Employee | Dept | Open Tasks | Overdue | Remaining Hrs | Load |");
            sb.AppendLine("|---|---|---|---|---|---|");
            foreach (var e in w.Employees.OrderByDescending(x => x.LoadRatio).Take(8))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"| {e.Name} | {e.Department} | {e.OpenTasks} | {e.OverdueTasks} | {e.RemainingHours:0.#}h | {e.Level} |");
            }
        }
        if (w.Insights.Count > 0)
        {
            sb.AppendLine();
            foreach (var ins in w.Insights.Take(4))
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- {ins}");
            }
        }

        return new AssistantToolOutcome(true, JsonSerializer.Serialize(new { w.Groups, TopEmployees = w.Employees.Take(10), w.Insights }), sb.ToString().TrimEnd());
    }

    // ---------------------------------------------------------------- helpers

    private DateOnly TodayIst() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);

    private static string FormatMinutes(int minutes)
    {
        var m = Math.Max(0, minutes);
        return string.Create(Inv, $"{m / 60}h {m % 60:D2}m");
    }

    private static AssistantToolOutcome DeniedOutcome() =>
        new(false, JsonSerializer.Serialize(new { error = ChatbotService.UnauthorizedReply }), ChatbotService.UnauthorizedReply);

    private static AssistantToolOutcome UnavailableOutcome(string message) =>
        new(true, JsonSerializer.Serialize(new { error = message }), message);

    private static (int Year, int Month) ParseMonthYear(string lower, DateOnly today)
    {
        if (lower.Contains("last month", StringComparison.Ordinal) || lower.Contains("previous month", StringComparison.Ordinal))
        {
            var prev = today.AddMonths(-1);
            return (prev.Year, prev.Month);
        }

        for (var m = 1; m <= 12; m++)
        {
            var full = Inv.DateTimeFormat.GetMonthName(m).ToLowerInvariant();
            var abbr = Inv.DateTimeFormat.GetAbbreviatedMonthName(m).ToLowerInvariant();
            if (lower.Contains(full, StringComparison.Ordinal) || System.Text.RegularExpressions.Regex.IsMatch(lower, $@"\b{abbr}\b"))
            {
                return (today.Year, m);
            }
        }

        return (today.Year, today.Month);
    }

    private static string? ParseLeaveStatusText(string lower)
    {
        if (lower.Contains("pending", StringComparison.Ordinal)) { return "Pending"; }
        if (lower.Contains("approved", StringComparison.Ordinal)) { return "Approved"; }
        if (lower.Contains("rejected", StringComparison.Ordinal)) { return "Rejected"; }
        if (lower.Contains("cancelled", StringComparison.Ordinal)) { return "Cancelled"; }
        return null;
    }

    private static Dictionary<string, JsonElement> ParseArgs(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                return doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone(), StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (JsonException)
        {
            // Ignore malformed model arguments and fall back to defaults.
        }

        return [];
    }

    private static int? GetInt(Dictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetInt32(out var v) ? v : null;

    private static bool? GetBool(Dictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind is JsonValueKind.True or JsonValueKind.False ? el.GetBoolean() : null;

    private async Task<IReadOnlyList<LeaveTypeDto>> GetCachedLeaveTypesAsync(CancellationToken ct)
    {
        var ttl = Math.Clamp(options.Value.ReferenceCacheMinutes, 0, 60);
        if (ttl > 0 && cache.TryGetValue("ia:ref:leave-types", out IReadOnlyList<LeaveTypeDto>? cached) && cached is not null)
        {
            return cached;
        }

        var res = await leaveConfigService.ListTypesAsync(false, ct);
        if (!res.IsSuccess)
        {
            return [];
        }

        if (ttl > 0)
        {
            cache.Set("ia:ref:leave-types", res.Value, TimeSpan.FromMinutes(ttl));
        }

        return res.Value;
    }

    private async Task<IReadOnlyList<HolidayDto>> GetCachedHolidaysAsync(int year, CancellationToken ct)
    {
        var ttl = Math.Clamp(options.Value.ReferenceCacheMinutes, 0, 60);
        var key = string.Create(Inv, $"ia:ref:holidays:{year}");
        if (ttl > 0 && cache.TryGetValue(key, out IReadOnlyList<HolidayDto>? cached) && cached is not null)
        {
            return cached;
        }

        var res = await holidayService.ListAsync(year, ct);
        if (!res.IsSuccess)
        {
            return [];
        }

        if (ttl > 0)
        {
            cache.Set(key, res.Value, TimeSpan.FromMinutes(ttl));
        }

        return res.Value;
    }

    private async Task<IReadOnlyList<DepartmentDto>> GetCachedDepartmentsAsync(CancellationToken ct)
    {
        var ttl = Math.Clamp(options.Value.ReferenceCacheMinutes, 0, 60);
        if (ttl > 0 && cache.TryGetValue("ia:ref:departments", out IReadOnlyList<DepartmentDto>? cached) && cached is not null)
        {
            return cached;
        }

        var list = await organizationService.ListDepartmentsAsync(ct);
        if (ttl > 0)
        {
            cache.Set("ia:ref:departments", list, TimeSpan.FromMinutes(ttl));
        }

        return list;
    }

    private static string? GetString(Dictionary<string, JsonElement> args, string key) =>
        args.TryGetValue(key, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;
}

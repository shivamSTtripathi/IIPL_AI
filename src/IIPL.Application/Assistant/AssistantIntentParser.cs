using System.Text.RegularExpressions;

namespace IIPL.Application.Assistant;

/// <summary>
/// Deterministic natural-language intent classifier and clarification detector.
/// Used both as a pre-authorization guard and as a resilient fallback when no external AI key is configured or reachable.
/// </summary>
public static partial class AssistantIntentParser
{
    public static class Intents
    {
        public const string Greeting = "greeting";
        public const string ClarificationNeeded = "clarification.needed";
        public const string AppHelp = "app.help";

        // Employee self-service
        public const string AttendanceToday = "attendance.today";
        public const string AttendanceYesterday = "attendance.yesterday";
        public const string AttendanceMonthly = "attendance.monthly";
        public const string AttendanceHistory = "attendance.history";
        public const string AttendanceRegularizationHelp = "attendance.regularization_help";
        public const string LeaveBalance = "leave.balance";
        public const string LeaveRequests = "leave.requests";
        public const string LeaveApplyHelp = "leave.apply_help";
        public const string LeavePolicyHelp = "leave.policy_help";
        public const string Holidays = "leave.holidays";
        public const string MyProjects = "projects.my";
        public const string MyTasks = "tasks.my";
        public const string MyTaskDependencies = "tasks.my_dependencies";
        public const string FieldVisits = "field.my";

        // HR / Manager / Super Admin
        public const string OrgAttendanceToday = "org.attendance_today";
        public const string OrgAttendanceMonthly = "org.attendance_monthly";
        public const string EmployeeAttendanceToday = "org.employee_attendance_today";
        public const string DepartmentAttendance = "org.department_attendance";
        public const string MissingAttendance = "org.missing_attendance";
        public const string TeamAttendance = "team.attendance";
        public const string EmployeeAttendanceLookup = "org.employee_attendance_lookup";
        public const string PendingLeaves = "org.pending_leaves";
        public const string LeaveSearch = "org.leave_search";
        public const string DepartmentLeaveSummary = "org.department_leave_summary";
        public const string EmployeeSearch = "org.employee_search";
        public const string WorkforceStats = "org.workforce_stats";
        public const string OverallProjectProgress = "org.overall_project_progress";
        public const string ScopedProjectProgress = "org.scoped_project_progress";
        public const string DelayedAssignments = "org.delayed_assignments";
        public const string PendingTeamTasks = "org.pending_tasks";
        public const string TeamWorkload = "org.team_workload";

        public const string GeneralUnknown = "general.unknown";
    }

    private static readonly string[] GreetingWords = ["hi", "hello", "hey", "good morning", "good afternoon", "good evening", "namaste"];

    public static AssistantIntentResult Classify(string message, IReadOnlyList<AssistantTurnDto>? history = null)
    {
        var text = (message ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return new AssistantIntentResult(Intents.ClarificationNeeded, 1.0, true,
                "Please type a question about your attendance, leaves, projects, or tasks.", null);
        }

        var lower = text.ToLowerInvariant();
        var tokens = lower.Split([' ', '\t', '\r', '\n', '?', '!', '.', ',', ';', ':'], StringSplitOptions.RemoveEmptyEntries);

        if (tokens.Length <= 3 && GreetingWords.Any(g => lower == g || lower.StartsWith(g + " ", StringComparison.Ordinal)))
        {
            return new AssistantIntentResult(Intents.Greeting, 0.95, false, null, null);
        }

        // Contextual follow-up resolution using the user's most recent conversation turns
        var followUp = TryResolveFollowUp(lower, tokens, history);
        if (followUp is not null)
        {
            return followUp;
        }

        // Ambiguous one-word or ultra-vague queries
        if (tokens.Length == 1 && lower is "attendance" or "leave" or "leaves" or "project" or "projects" or "task" or "tasks" or "help" or "status" or "report" or "reports")
        {
            var prompt = lower switch
            {
                "attendance" => "Would you like to check **today's attendance**, your **monthly summary**, or **team/organization attendance**?",
                "leave" or "leaves" => "Would you like to see your **leave balance**, your **leave requests**, **pending approvals**, or **how to apply for leave**?",
                "project" or "projects" => "Would you like to see your **assigned projects** or **overall project progress**?",
                "task" or "tasks" => "Would you like to see your **pending tasks** or **delayed/team task assignments**?",
                "report" or "reports" => "Which report are you looking for — **attendance summary**, **leave reports**, or **project reports**?",
                _ => "Could you tell me a bit more about what you need help with (attendance, leave, projects, tasks, or team status)?"
            };
            return new AssistantIntentResult(Intents.ClarificationNeeded, 0.9, true, prompt, null);
        }

        // Regularization / missed punch guidance vs HR missing attendance lookup
        if (ContainsAny(lower, "missing attendance", "missing punch", "employees with missing", "who missed"))
        {
            return new AssistantIntentResult(Intents.MissingAttendance, 0.92, false, null, "Attendance.Scoped");
        }

        if (ContainsAny(lower, "regulariz", "missed punch", "forgot to check out", "forgot punch", "missed attendance", "incomplete attendance"))
        {
            return new AssistantIntentResult(Intents.AttendanceRegularizationHelp, 0.92, false, null, "Attendance.Self");
        }

        // How-to / guidance questions
        if (ContainsAny(lower, "how to apply", "how can i apply", "apply for leave", "leave process"))
        {
            return new AssistantIntentResult(Intents.LeaveApplyHelp, 0.92, false, null, "Leave.Self");
        }

        if (ContainsAny(lower, "leave policy", "leave rule", "carry forward", "sick leave rule", "casual leave rule"))
        {
            return new AssistantIntentResult(Intents.LeavePolicyHelp, 0.88, false, null, "Leave.Self");
        }

        if (ContainsAny(lower, "holiday", "holidays", "public holiday"))
        {
            return new AssistantIntentResult(Intents.Holidays, 0.9, false, null, "Leave.Calendar");
        }

        if (ContainsAny(lower, "how do i", "how can i", "how to use", "where can i", "update my profile", "change password", "access reports"))
        {
            return new AssistantIntentResult(Intents.AppHelp, 0.85, false, null, null);
        }

        // HR / Super Admin Leave Management
        if (ContainsAny(lower, "department-wise leave", "department leave", "leave by department", "leave statistics"))
        {
            return new AssistantIntentResult(Intents.DepartmentLeaveSummary, 0.92, false, null, "Leave.Reports");
        }

        if (ContainsAny(lower, "pending leave", "leave approval", "leave applications", "awaiting approval", "leaves to approve",
                "approved leave applications", "rejected leave applications", "organization-wide leave"))
        {
            return new AssistantIntentResult(Intents.PendingLeaves, 0.92, false, null, "Leave.Approvals");
        }

        if (ContainsAny(lower, "search leave", "leave request for", "leave requests of", "leave requests by", "leave history of", "leave history for"))
        {
            return new AssistantIntentResult(Intents.LeaveSearch, 0.9, false, null, "Leave.Approvals");
        }

        // HR / Manager / Super Admin Attendance & Workforce
        if (ContainsAny(lower, "department-wise attendance", "department attendance", "attendance by department"))
        {
            return new AssistantIntentResult(Intents.DepartmentAttendance, 0.92, false, null, "Attendance.Scoped");
        }

        if (ContainsAny(lower, "workforce statistics", "department-wise workforce", "employee statistics", "headcount", "workforce summary", "department information"))
        {
            return new AssistantIntentResult(Intents.WorkforceStats, 0.9, false, null, "Employees.Org");
        }

        if (ContainsAny(lower, "overall attendance", "organization attendance", "organization-wide attendance", "company attendance", "all employee attendance"))
        {
            return new AssistantIntentResult(Intents.OrgAttendanceToday, 0.93, false, null, "Attendance.Org");
        }

        if (ContainsAny(lower, "today's employee attendance", "employee attendance today", "employees attendance today", "late arrivals"))
        {
            return new AssistantIntentResult(Intents.EmployeeAttendanceToday, 0.92, false, null, "Attendance.Scoped");
        }

        if (ContainsAny(lower, "attendance of ", "attendance for ", "search attendance"))
        {
            return new AssistantIntentResult(Intents.EmployeeAttendanceLookup, 0.9, false, null, "Attendance.Scoped");
        }

        if (ContainsAny(lower, "team's attendance", "team attendance", "my team", "team working hours"))
        {
            return new AssistantIntentResult(Intents.TeamAttendance, 0.92, false, null, "Attendance.Scoped");
        }

        if (ContainsAny(lower, "search employee", "find employee", "employee details", "employee profile", "list employees"))
        {
            return new AssistantIntentResult(Intents.EmployeeSearch, 0.88, false, null, "Employees.Scoped");
        }

        // Manager / Super Admin Project Monitoring & Workload
        if (ContainsAny(lower, "overall project", "all projects", "organization project", "overall workload"))
        {
            return new AssistantIntentResult(Intents.OverallProjectProgress, 0.91, false, null, "Projects.Org");
        }

        if (ContainsAny(lower, "delayed", "overdue assignment", "bottleneck", "behind schedule"))
        {
            return new AssistantIntentResult(Intents.DelayedAssignments, 0.9, false, null, "Projects.Reports");
        }

        if (ContainsAny(lower, "workload", "overloaded", "team load", "pending assignments"))
        {
            return new AssistantIntentResult(Intents.TeamWorkload, 0.9, false, null, "Projects.WorkReports");
        }

        if (ContainsAny(lower, "my project progress", "project progress", "project summary", "project summaries"))
        {
            return new AssistantIntentResult(Intents.ScopedProjectProgress, 0.89, false, null, "Projects.View");
        }

        if (ContainsAny(lower, "which tasks are pending", "team tasks", "all pending tasks", "employee task assignments"))
        {
            return new AssistantIntentResult(Intents.PendingTeamTasks, 0.88, false, null, "Projects.View");
        }

        // Employee self-service queries
        if (ContainsAny(lower, "leave balance", "remaining leave", "leaves remaining", "how many leaves", "my leaves left"))
        {
            return new AssistantIntentResult(Intents.LeaveBalance, 0.93, false, null, "Leave.Self");
        }

        if (ContainsAny(lower, "leave request", "leave approved", "leave status", "leave history", "my leave"))
        {
            return new AssistantIntentResult(Intents.LeaveRequests, 0.9, false, null, "Leave.Self");
        }

        if (ContainsAny(lower, "yesterday") && ContainsAny(lower, "attendance", "check", "punch", "hours", "work"))
        {
            return new AssistantIntentResult(Intents.AttendanceYesterday, 0.9, false, null, "Attendance.Self");
        }

        if (ContainsAny(lower, "monthly attendance", "this month", "attendance summary", "attendance trend"))
        {
            if (ContainsAny(lower, "overall", "organization", "company", "all", "department", "give me the monthly"))
            {
                return new AssistantIntentResult(Intents.OrgAttendanceMonthly, 0.91, false, null, "Attendance.Org");
            }

            return new AssistantIntentResult(Intents.AttendanceMonthly, 0.9, false, null, "Attendance.Self");
        }

        if (ContainsAny(lower, "attendance", "check in", "checked in", "check-in", "check out", "punch", "working hours", "hours today"))
        {
            return new AssistantIntentResult(Intents.AttendanceToday, 0.92, false, null, "Attendance.Self");
        }

        if (ContainsAny(lower, "field visit", "field assignment"))
        {
            return new AssistantIntentResult(Intents.FieldVisits, 0.9, false, null, "Field.Self");
        }

        if (ContainsAny(lower, "my project", "assigned project", "current project", "project status"))
        {
            return new AssistantIntentResult(Intents.MyProjects, 0.92, false, null, "Projects.View");
        }

        if (ContainsAny(lower, "dependenc", "prerequisite", "blocking my task", "what blocks"))
        {
            return new AssistantIntentResult(Intents.MyTaskDependencies, 0.9, false, null, "Projects.View");
        }

        if (ContainsAny(lower, "my task", "pending task", "assigned to me", "task deadline", "my pending", "what tasks", "task status"))
        {
            return new AssistantIntentResult(Intents.MyTasks, 0.92, false, null, "Projects.View");
        }

        return new AssistantIntentResult(Intents.GeneralUnknown, 0.4, false, null, null);
    }

    public static string? ExtractSearchTarget(string? message)
    {
        var raw = message ?? string.Empty;
        var match = SearchTargetRegex().Match(raw);
        if (!match.Success)
        {
            match = FollowUpTargetRegex().Match(raw);
        }

        if (!match.Success)
        {
            return null;
        }

        var value = match.Groups[1].Value.Trim(' ', '?', '.', '!', '"', '\'');
        if (FollowUpNonTargetWords.Contains(value))
        {
            return null;
        }

        return value.Length >= 2 ? value : null;
    }

    private static AssistantIntentResult? TryResolveFollowUp(string lower, string[] tokens, IReadOnlyList<AssistantTurnDto>? history)
    {
        if (tokens.Length > 7)
        {
            return null;
        }

        var isFollowUpLead = ContainsAny(lower, "what about", "how about", "and yesterday", "and pending", "only pending",
            "any missing", "anyone missing", "who missed", "any delayed", "any blockers", "what blocks", "yesterday",
            "this month", "last month", "what about holidays", "how do i apply", "and holidays", "dependencies", "workload");

        if (!isFollowUpLead && !(tokens.Length <= 3 && (lower.StartsWith("and ", StringComparison.Ordinal) || lower.StartsWith("also ", StringComparison.Ordinal))))
        {
            return null;
        }

        var recentUserTurns = history?
            .Where(t => t.Role == "user")
            .TakeLast(3)
            .Select(t => t.Content.ToLowerInvariant())
            .ToList() ?? [];

        if (recentUserTurns.Count == 0)
        {
            if (ContainsAny(lower, "what about", "how about") && !ContainsAny(lower, "attendance", "leave", "project", "task", "holiday"))
            {
                return new AssistantIntentResult(Intents.ClarificationNeeded, 0.85, true,
                    "Could you clarify what you would like to check — attendance, leave, projects, or tasks?", null);
            }
            return null;
        }

        var prevContext = string.Join(" ", recentUserTurns);
        var inOrgAttendanceContext = ContainsAny(prevContext, "overall attendance", "organization", "employee attendance", "team's attendance", "team attendance", "department attendance", "department-wise attendance");
        var inOwnAttendanceContext = ContainsAny(prevContext, "attendance", "check in", "checked in", "punch", "hours");
        var inLeaveContext = ContainsAny(prevContext, "leave", "holiday", "holidays");
        var inOrgProjectContext = ContainsAny(prevContext, "project progress", "overall project", "team's", "team workload", "delayed", "pending assignments");
        var inOwnProjectContext = ContainsAny(prevContext, "project", "task", "dependencies");

        if (ContainsAny(lower, "yesterday") && inOwnAttendanceContext)
        {
            return new AssistantIntentResult(Intents.AttendanceYesterday, 0.9, false, null, "Attendance.Self");
        }

        if (ContainsAny(lower, "this month", "last month", "monthly") && inOrgAttendanceContext)
        {
            return new AssistantIntentResult(Intents.OrgAttendanceMonthly, 0.9, false, null, "Attendance.Org");
        }

        if (ContainsAny(lower, "this month", "last month", "monthly") && inOwnAttendanceContext)
        {
            return new AssistantIntentResult(Intents.AttendanceMonthly, 0.9, false, null, "Attendance.Self");
        }

        if (ContainsAny(lower, "missing", "who missed") && (inOrgAttendanceContext || inOwnAttendanceContext))
        {
            return new AssistantIntentResult(Intents.MissingAttendance, 0.9, false, null, "Attendance.Scoped");
        }

        if (ContainsAny(lower, "holiday", "holidays") && inLeaveContext)
        {
            return new AssistantIntentResult(Intents.Holidays, 0.9, false, null, "Leave.Calendar");
        }

        if (ContainsAny(lower, "how to apply", "how do i apply", "how can i apply") && inLeaveContext)
        {
            return new AssistantIntentResult(Intents.LeaveApplyHelp, 0.9, false, null, "Leave.Self");
        }

        if (ContainsAny(lower, "pending") && ContainsAny(prevContext, "pending leave", "leave approval", "leave applications"))
        {
            return new AssistantIntentResult(Intents.PendingLeaves, 0.9, false, null, "Leave.Approvals");
        }

        if (ContainsAny(lower, "pending") && inLeaveContext)
        {
            return new AssistantIntentResult(Intents.LeaveRequests, 0.9, false, null, "Leave.Self");
        }

        if (ContainsAny(lower, "delayed", "overdue") && (inOrgProjectContext || inOwnProjectContext))
        {
            return new AssistantIntentResult(Intents.DelayedAssignments, 0.9, false, null, "Projects.Reports");
        }

        if (ContainsAny(lower, "workload") && (inOrgProjectContext || inOwnProjectContext))
        {
            return new AssistantIntentResult(Intents.TeamWorkload, 0.9, false, null, "Projects.WorkReports");
        }

        if (ContainsAny(lower, "dependenc", "blocker", "blocking") && inOwnProjectContext)
        {
            return new AssistantIntentResult(Intents.MyTaskDependencies, 0.9, false, null, "Projects.View");
        }

        if (ContainsAny(lower, "pending") && inOwnProjectContext)
        {
            return new AssistantIntentResult(Intents.MyTasks, 0.9, false, null, "Projects.View");
        }

        // Follow-up switching to another employee name ("What about Priya?" after "Show attendance for Rohan" or "Search leave for Rohan")
        var candidate = ExtractSearchTarget(lower);
        if (candidate is not null)
        {
            if (ContainsAny(prevContext, "leave", "leave request"))
            {
                return new AssistantIntentResult(Intents.LeaveSearch, 0.9, false, null, "Leave.Approvals");
            }
            if (ContainsAny(prevContext, "attendance"))
            {
                return new AssistantIntentResult(Intents.EmployeeAttendanceLookup, 0.9, false, null, "Attendance.Scoped");
            }
            if (ContainsAny(prevContext, "employee"))
            {
                return new AssistantIntentResult(Intents.EmployeeSearch, 0.89, false, null, "Employees.Scoped");
            }
        }

        return null;
    }

    private static readonly HashSet<string> FollowUpNonTargetWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "yesterday", "today", "tomorrow", "this month", "last month", "pending", "approved", "rejected",
        "attendance", "leave", "leaves", "holidays", "holiday", "projects", "project", "tasks", "task",
        "delayed", "workload", "dependencies", "missing", "me", "mine", "team", "department"
    };

    [GeneratedRegex(@"(?:\bfor|\bof|\bnamed|\bemployee)\s+([A-Za-z0-9 .-]{2,50})", RegexOptions.IgnoreCase)]
    private static partial Regex SearchTargetRegex();

    [GeneratedRegex(@"(?:^|\b(?:what about|how about|and|also))\s+([A-Za-z][A-Za-z0-9 .-]{1,40})\??$", RegexOptions.IgnoreCase)]
    private static partial Regex FollowUpTargetRegex();

    private static bool ContainsAny(string text, params string[] terms) =>
        terms.Any(t => text.Contains(t, StringComparison.Ordinal));
}

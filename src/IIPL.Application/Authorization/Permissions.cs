using System.Reflection;

namespace IIPL.Application.Authorization;

/// <summary>
/// Permission names. They are seeded into the database and assigned to roles there, so role rights can be
/// changed without code changes. Code only references the names.
/// </summary>
public static class Permissions
{
    public static class System
    {
        public const string ManageRoles = "System.ManageRoles";
        public const string ManageAdministrators = "System.ManageAdministrators";
        public const string ViewAuditLogs = "System.ViewAuditLogs";
    }

    public static class Organization
    {
        public const string View = "Organization.View";
        public const string Manage = "Organization.Manage";
    }

    public static class Locations
    {
        public const string View = "Locations.View";
        public const string Manage = "Locations.Manage";
    }

    public static class Shifts
    {
        public const string View = "Shifts.View";
        public const string Manage = "Shifts.Manage";
    }

    public static class Employees
    {
        public const string View = "Employees.View";
        public const string Manage = "Employees.Manage";
    }

    public static class Attendance
    {
        public const string Mark = "Attendance.Mark";
        public const string ViewTeam = "Attendance.ViewTeam";
        public const string ViewDepartment = "Attendance.ViewDepartment";
        public const string ViewAll = "Attendance.ViewAll";

        /// <summary>See coordinates of other employees' attendance events (always audited).</summary>
        public const string ViewOthersLocation = "Attendance.ViewOthersLocation";
    }

    public static class Field
    {
        public const string Perform = "Field.Perform";
        public const string Assign = "Field.Assign";
        public const string Review = "Field.Review";
    }

    public static class Dashboard
    {
        public const string ViewManagement = "Dashboard.ViewManagement";
    }

    /// <summary>Phase 2: project, module, task, workload and dependency management.</summary>
    public static class Projects
    {
        public const string View = "Projects.View";
        public const string Create = "Projects.Create";
        public const string Edit = "Projects.Edit";
        public const string Manage = "Projects.Manage";
        public const string AssignEmployees = "Projects.AssignEmployees";
        public const string ManageModules = "Projects.ManageModules";
        public const string ManageTasks = "Projects.ManageTasks";
        public const string UpdateOwnTasks = "Projects.UpdateOwnTasks";
        public const string ViewAllEmployeeTasks = "Projects.ViewAllEmployeeTasks";
        public const string ViewDependencies = "Projects.ViewDependencies";
        public const string ManageDependencies = "Projects.ManageDependencies";
        public const string ViewReports = "Projects.ViewReports";
        public const string ViewEmployeeWorkReports = "Projects.ViewEmployeeWorkReports";
    }

    /// <summary>IIPL Teams: internal employee communication, file sharing and authorized compliance monitoring.</summary>
    public static class Teams
    {
        public const string Access = "Teams.Access";
        public const string SendMessages = "Teams.SendMessages";
        public const string CreateGroupChats = "Teams.CreateGroupChats";
        public const string ManageGroupMembers = "Teams.ManageGroupMembers";
        public const string ShareFiles = "Teams.ShareFiles";
        public const string DownloadSharedFiles = "Teams.DownloadSharedFiles";
        public const string SearchMessages = "Teams.SearchMessages";

        // Management communication monitoring permissions (never granted to ordinary employees).
        public const string ViewAllConversations = "Teams.ViewAllConversations";
        public const string ViewDepartmentConversations = "Teams.ViewDepartmentConversations";
        public const string ViewConversationAttachments = "Teams.ViewConversationAttachments";
        public const string ExportCommunicationRecords = "Teams.ExportCommunicationRecords";
        public const string ViewCommunicationAuditLogs = "Teams.ViewCommunicationAuditLogs";
    }

    /// <summary>
    /// Leave, holiday and birthday management. Approval routing is permission-driven: an applicant who holds
    /// <see cref="ApproveStandard"/> (e.g. HR) is routed to <see cref="ApproveEscalated"/> (Super Admin). Nobody decides their own leave.
    /// </summary>
    public static class Leave
    {
        public const string Apply = "Leave.Apply";
        public const string ViewCalendar = "Leave.ViewCalendar";
        public const string ViewAll = "Leave.ViewAll";
        public const string ApproveStandard = "Leave.ApproveStandard";
        public const string ApproveEscalated = "Leave.ApproveEscalated";
        public const string Override = "Leave.Override";
        public const string CancelApproved = "Leave.CancelApproved";
        public const string RecordOnBehalf = "Leave.RecordOnBehalf";
        public const string ViewAttachments = "Leave.ViewAttachments";
        public const string ManageBalances = "Leave.ManageBalances";
        public const string ManageTypes = "Leave.ManageTypes";
        public const string ManageHolidays = "Leave.ManageHolidays";
        public const string ViewReports = "Leave.ViewReports";
    }

    public sealed record PermissionInfo(string Name, string Group, string Description);

    private static readonly Dictionary<string, string> Descriptions = new(StringComparer.Ordinal)
    {
        [System.ManageRoles] = "Create roles and change role permissions",
        [System.ManageAdministrators] = "Create and manage administrator accounts",
        [System.ViewAuditLogs] = "View audit logs",
        [Organization.View] = "View branches, departments and designations",
        [Organization.Manage] = "Create and edit branches, departments and designations",
        [Locations.View] = "View office locations and geofences",
        [Locations.Manage] = "Configure office locations and geofences",
        [Shifts.View] = "View shifts and attendance policies",
        [Shifts.Manage] = "Configure shifts and attendance policies",
        [Employees.View] = "View employee profiles within data scope",
        [Employees.Manage] = "Onboard employees and edit employee records",
        [Attendance.Mark] = "Check in and check out (own attendance)",
        [Attendance.ViewTeam] = "View attendance of direct reports",
        [Attendance.ViewDepartment] = "View attendance of own department",
        [Attendance.ViewAll] = "View attendance of the whole organization",
        [Attendance.ViewOthersLocation] = "View recorded locations of other employees (audited)",
        [Field.Perform] = "Accept field assignments and check in/out of visits",
        [Field.Assign] = "Create field assignments for employees in scope",
        [Field.Review] = "Review completed field visits in scope",
        [Dashboard.ViewManagement] = "Open the management (MD/manager) dashboard",
        [Projects.View] = "View projects in scope (own assignments, or all with 'view all employee tasks')",
        [Projects.Create] = "Create projects",
        [Projects.Edit] = "Edit project details, dates, priority and status",
        [Projects.Manage] = "Activate, deactivate, archive and restore projects and assign project managers",
        [Projects.AssignEmployees] = "Add and release project members in any project",
        [Projects.ManageModules] = "Create and edit modules and module assignments in any project",
        [Projects.ManageTasks] = "Create, assign and edit tasks in any project",
        [Projects.UpdateOwnTasks] = "Update own tasks, progress, blockers and daily work updates",
        [Projects.ViewAllEmployeeTasks] = "View every employee's projects, tasks and work updates",
        [Projects.ViewDependencies] = "View module/task dependencies and the dependency graph",
        [Projects.ManageDependencies] = "Create, approve and remove module and task dependencies",
        [Projects.ViewReports] = "View project reports, project dashboard statistics and exports",
        [Projects.ViewEmployeeWorkReports] = "View employee work, workload and contribution reports",
        [Teams.Access] = "Open the IIPL Teams messaging module",
        [Teams.SendMessages] = "Send, reply, edit, delete and react to messages",
        [Teams.CreateGroupChats] = "Create group conversations",
        [Teams.ManageGroupMembers] = "Add, remove and manage members in owned/administered groups",
        [Teams.ShareFiles] = "Upload and share files and documents in conversations",
        [Teams.DownloadSharedFiles] = "Download and preview shared attachments in own conversations",
        [Teams.SearchMessages] = "Search messages within permitted conversations",
        [Teams.ViewAllConversations] = "Inspect all company conversations for compliance monitoring (audited)",
        [Teams.ViewDepartmentConversations] = "Inspect permitted department conversations for compliance monitoring (audited)",
        [Teams.ViewConversationAttachments] = "Inspect shared attachments during communication monitoring (audited)",
        [Teams.ExportCommunicationRecords] = "Export authorized business communication records (audited)",
        [Teams.ViewCommunicationAuditLogs] = "View communication monitoring inspection audit logs",
        [Leave.Apply] = "Apply for leave; view and cancel own pending applications, own balance and history",
        [Leave.ViewCalendar] = "View the leave calendar, holiday list, working-days calendar and birthday calendar",
        [Leave.ViewAll] = "View every employee's leave applications, history and balances",
        [Leave.ApproveStandard] = "Approve or reject employees' leave (standard tier)",
        [Leave.ApproveEscalated] = "Approve or reject leave of approvers such as HR (escalated tier)",
        [Leave.Override] = "Override leave decisions and re-route pending applications (audited)",
        [Leave.CancelApproved] = "Cancel approved leave with remarks (balance is restored)",
        [Leave.RecordOnBehalf] = "Record leave on an employee's behalf, including backdated leave",
        [Leave.ViewAttachments] = "Open other employees' leave supporting documents (audited)",
        [Leave.ManageBalances] = "Allocate and adjust leave balances (remarks mandatory, audited)",
        [Leave.ManageTypes] = "Configure leave types, policies, entitlements and leave settings",
        [Leave.ManageHolidays] = "Add, edit and delete company holidays",
        [Leave.ViewReports] = "View and export leave reports",
    };

    public static IReadOnlyList<PermissionInfo> All { get; } = typeof(Permissions)
        .GetNestedTypes(BindingFlags.Public | BindingFlags.Static)
        .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Select(name => new PermissionInfo(name, t.Name, Descriptions.GetValueOrDefault(name, name))))
        .ToList();
}

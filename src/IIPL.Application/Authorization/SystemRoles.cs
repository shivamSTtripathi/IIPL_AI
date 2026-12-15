using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Authorization;

/// <summary>Built-in roles and their initial permissions. Permissions can be changed later in the admin UI.</summary>
public static class SystemRoles
{
    public const string SuperAdministrator = "Super Administrator";
    public const string ManagingDirector = "Managing Director";
    public const string Administrator = "Administrator";
    public const string HrManager = "HR Manager";
    public const string DepartmentManager = "Department Manager";
    public const string TeamLeader = "Team Leader";
    public const string Auditor = "Auditor";
    public const string SalesExecutive = "Sales Executive";
    public const string Developer = "Developer";
    public const string Employee = "Employee";
    public const string FieldEmployee = "Field Employee";
    public const string AccountsEmployee = "Accounts Employee";
    public const string ReportingViewer = "Reporting Viewer";

    public sealed record RoleDefinition(string Name, string Description, IReadOnlyList<string> Permissions);

    private static readonly string[] AllPermissions = [.. P.All.Select(p => p.Name)];

    // Phase 2 project permissions (see Permissions.Projects).
    private static readonly string[] AllProjectPermissions = [.. P.All.Where(p => p.Group == nameof(P.Projects)).Select(p => p.Name)];

    private static readonly string[] ProjectViewerPermissions =
    [
        P.Projects.View, P.Projects.ViewDependencies, P.Projects.ViewReports, P.Projects.ViewEmployeeWorkReports, P.Projects.UpdateOwnTasks,
    ];

    private static readonly string[] TeamsEmployeePermissions =
    [
        P.Teams.Access, P.Teams.SendMessages, P.Teams.CreateGroupChats, P.Teams.ManageGroupMembers,
        P.Teams.ShareFiles, P.Teams.DownloadSharedFiles, P.Teams.SearchMessages,
    ];

    public static IReadOnlyList<RoleDefinition> Defaults { get; } =
    [
        new(SuperAdministrator, "Complete system configuration", AllPermissions),
        new(ManagingDirector, "Organization-wide executive view", [
            P.Organization.View, P.Locations.View, P.Shifts.View, P.Employees.View, P.Attendance.Mark, P.Attendance.ViewAll,
            P.Attendance.ViewOthersLocation, P.Field.Assign, P.Field.Review, P.Dashboard.ViewManagement, P.System.ViewAuditLogs,
            .. AllProjectPermissions, .. TeamsEmployeePermissions]),
        new(Administrator, "Day-to-day system administration", [
            P.Organization.View, P.Organization.Manage, P.Locations.View, P.Locations.Manage, P.Shifts.View, P.Shifts.Manage,
            P.Employees.View, P.Employees.Manage, P.Attendance.Mark, P.Attendance.ViewAll, P.Attendance.ViewOthersLocation,
            P.Field.Assign, P.Field.Review, P.Dashboard.ViewManagement, P.System.ViewAuditLogs,
            .. AllProjectPermissions, .. TeamsEmployeePermissions,
            P.Teams.ViewAllConversations, P.Teams.ViewConversationAttachments, P.Teams.ViewCommunicationAuditLogs]),
        new(HrManager, "Onboarding, policies and attendance administration", [
            P.Organization.View, P.Organization.Manage, P.Locations.View, P.Shifts.View, P.Shifts.Manage, P.Employees.View,
            P.Employees.Manage, P.Attendance.Mark, P.Attendance.ViewAll, P.Dashboard.ViewManagement,
            .. TeamsEmployeePermissions,
            P.Teams.ViewAllConversations, P.Teams.ViewConversationAttachments, P.Teams.ExportCommunicationRecords, P.Teams.ViewCommunicationAuditLogs]),
        new(DepartmentManager, "Manages a department", [
            P.Organization.View, P.Employees.View, P.Attendance.Mark, P.Attendance.ViewDepartment, P.Attendance.ViewOthersLocation,
            P.Field.Assign, P.Field.Review, P.Dashboard.ViewManagement, .. ProjectViewerPermissions, .. TeamsEmployeePermissions]),
        new(TeamLeader, "Leads a team of direct reports", [
            P.Employees.View, P.Attendance.Mark, P.Attendance.ViewTeam, P.Field.Assign, P.Field.Review, P.Dashboard.ViewManagement,
            .. ProjectViewerPermissions, .. TeamsEmployeePermissions]),
        new(Auditor, "Field audits at external locations", [P.Attendance.Mark, P.Field.Perform, .. TeamsEmployeePermissions]),
        new(SalesExecutive, "Customer visits", [P.Attendance.Mark, P.Field.Perform, .. TeamsEmployeePermissions]),
        new(Developer, "Office or approved remote work", [P.Attendance.Mark, P.Field.Perform, .. TeamsEmployeePermissions]),
        new(Employee, "Standard employee self-service", [P.Attendance.Mark, P.Projects.View, P.Projects.UpdateOwnTasks, .. TeamsEmployeePermissions]),
        new(FieldEmployee, "Works mainly at field locations", [P.Attendance.Mark, P.Field.Perform, .. TeamsEmployeePermissions]),
        new(AccountsEmployee, "Accounts staff", [P.Attendance.Mark, .. TeamsEmployeePermissions]),
        new(ReportingViewer, "Read-only organization reports", [P.Attendance.ViewAll, P.Dashboard.ViewManagement, P.Organization.View, P.Teams.Access]),
    ];

    /// <summary>Roles that only a Super Administrator may grant (FR-026).</summary>
    public static IReadOnlySet<string> Privileged { get; } = new HashSet<string>(StringComparer.Ordinal) { SuperAdministrator, Administrator };
}

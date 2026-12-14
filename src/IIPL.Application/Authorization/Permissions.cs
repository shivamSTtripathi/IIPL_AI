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
    };

    public static IReadOnlyList<PermissionInfo> All { get; } = typeof(Permissions)
        .GetNestedTypes(BindingFlags.Public | BindingFlags.Static)
        .SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .Select(name => new PermissionInfo(name, t.Name, Descriptions.GetValueOrDefault(name, name))))
        .ToList();
}

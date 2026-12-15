using IIPL.Application.Abstractions;
using IIPL.Application.Projects;
using IIPL.Domain.Organization;
using P = IIPL.Application.Authorization.Permissions.Projects;

namespace IIPL.Application.ProjectMonitoring;

/// <summary>Employees whose project work the caller may see (Steps 6 and 9).</summary>
internal static class EmployeeScope
{
    /// <summary>
    /// Projects.ViewAllEmployeeTasks sees everyone; Projects.ViewEmployeeWorkReports sees the existing attendance data scope
    /// (team / department / organization). Null when the caller has neither.
    /// </summary>
    public static async Task<IQueryable<Employee>?> InScopeAsync(IApplicationDbContext db, IProjectAccessService access, IDataScopeService dataScope,
        CancellationToken cancellationToken)
    {
        var perms = await access.GetPermissionsAsync(cancellationToken);
        if (perms.Contains(P.ViewAllEmployeeTasks))
        {
            return db.Employees;
        }

        if (!perms.Contains(P.ViewEmployeeWorkReports))
        {
            return null;
        }

        var scope = await dataScope.GetAttendanceScopeAsync(cancellationToken);
        return scope.Level == DataScopeLevel.None ? null : dataScope.Apply(db.Employees, scope);
    }
}

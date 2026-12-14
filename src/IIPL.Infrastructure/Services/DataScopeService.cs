using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Domain.Organization;
using IIPL.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Infrastructure.Services;

/// <summary>Turns permissions into a data scope: Organization &gt; Department &gt; Team (direct reports) &gt; Self.</summary>
public sealed class DataScopeService(AppDbContext db, ICurrentUser currentUser, IPermissionService permissions) : IDataScopeService
{
    private DataScope? _cached;

    public async Task<DataScope> GetAttendanceScopeAsync(CancellationToken cancellationToken = default)
    {
        if (_cached is not null)
        {
            return _cached;
        }

        if (currentUser.UserId is not { } userId)
        {
            return DataScope.None;
        }

        var perms = await permissions.GetPermissionsAsync(userId, cancellationToken);
        var employeeId = currentUser.EmployeeId;
        int? departmentId = employeeId is { } eid
            ? await db.Employees.AsNoTracking().Where(e => e.Id == eid).Select(e => (int?)e.DepartmentId).FirstOrDefaultAsync(cancellationToken)
            : null;

        _cached = perms.Contains(Permissions.Attendance.ViewAll) ? new DataScope(DataScopeLevel.Organization, employeeId, departmentId)
            : perms.Contains(Permissions.Attendance.ViewDepartment) && departmentId.HasValue ? new DataScope(DataScopeLevel.Department, employeeId, departmentId)
            : perms.Contains(Permissions.Attendance.ViewTeam) && employeeId.HasValue ? new DataScope(DataScopeLevel.Team, employeeId, departmentId)
            : employeeId.HasValue ? new DataScope(DataScopeLevel.Self, employeeId, departmentId)
            : DataScope.None;
        return _cached;
    }

    public IQueryable<Employee> Apply(IQueryable<Employee> employees, DataScope scope) => scope.Level switch
    {
        DataScopeLevel.Organization => employees,
        DataScopeLevel.Department => employees.Where(e => e.DepartmentId == scope.DepartmentId),
        DataScopeLevel.Team => employees.Where(e => e.ManagerId == scope.EmployeeId || e.Id == scope.EmployeeId),
        DataScopeLevel.Self => employees.Where(e => e.Id == scope.EmployeeId),
        _ => employees.Where(_ => false),
    };

    public async Task<bool> CanAccessEmployeeAsync(int employeeId, CancellationToken cancellationToken = default)
    {
        var scope = await GetAttendanceScopeAsync(cancellationToken);
        return await Apply(db.Employees.AsNoTracking(), scope).AnyAsync(e => e.Id == employeeId, cancellationToken);
    }
}

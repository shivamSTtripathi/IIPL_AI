using IIPL.Application.Abstractions;
using IIPL.Domain.Projects;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions.Projects;

namespace IIPL.Application.Projects;

/// <summary>What the current user may do with one project.</summary>
public sealed record ProjectAccess(
    bool Exists,
    bool CanView,
    bool CanEdit,
    bool CanManage,
    bool CanAssignMembers,
    bool CanManageModules,
    bool CanManageTasks,
    bool IsProjectManager,
    bool IsMember,
    bool CanViewDependencies = false,
    bool CanManageDependencies = false)
{
    public static ProjectAccess None { get; } = new(false, false, false, false, false, false, false, false, false);
}

public interface IProjectAccessService
{
    /// <summary>Effective permissions of the current user (empty when signed out).</summary>
    Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken cancellationToken = default);

    /// <summary>Projects the current user may see. Soft-deleted projects are excluded by the global filter.</summary>
    Task<IQueryable<Project>> VisibleProjectsAsync(CancellationToken cancellationToken = default);

    Task<ProjectAccess> GetAccessAsync(int projectId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Project scoping:
/// <list type="bullet">
/// <item>Projects.ViewAllEmployeeTasks: every project.</item>
/// <item>Otherwise Projects.View: projects the user manages or is (or was) a member of, plus projects with members inside the user's
/// existing department/team data scope (reuses <see cref="IDataScopeService"/> without changing it).</item>
/// <item>Management rights: the global permission, or being that project's manager (resource-based).</item>
/// </list>
/// </summary>
public sealed class ProjectAccessService(
    IApplicationDbContext db,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IDataScopeService dataScope) : IProjectAccessService
{
    private static readonly IReadOnlySet<string> NoPermissions = new HashSet<string>(StringComparer.Ordinal);
    private IReadOnlySet<string>? _permissions;

    public async Task<IReadOnlySet<string>> GetPermissionsAsync(CancellationToken cancellationToken = default)
    {
        if (_permissions is not null)
        {
            return _permissions;
        }

        _permissions = currentUser.UserId is { } userId ? await permissions.GetPermissionsAsync(userId, cancellationToken) : NoPermissions;
        return _permissions;
    }

    public async Task<IQueryable<Project>> VisibleProjectsAsync(CancellationToken cancellationToken = default)
    {
        var perms = await GetPermissionsAsync(cancellationToken);
        IQueryable<Project> projects = db.Projects;
        if (perms.Contains(P.ViewAllEmployeeTasks))
        {
            return projects;
        }

        if (!perms.Contains(P.View) || currentUser.EmployeeId is not { } me)
        {
            return projects.Where(_ => false);
        }

        var scope = await dataScope.GetAttendanceScopeAsync(cancellationToken);
        if (scope.Level is DataScopeLevel.Department or DataScopeLevel.Team)
        {
            var inScope = dataScope.Apply(db.Employees, scope).Select(e => e.Id);
            return projects.Where(p => p.ProjectManagerEmployeeId == me
                || db.ProjectMembers.Any(m => m.ProjectId == p.Id && (m.EmployeeId == me || inScope.Contains(m.EmployeeId))));
        }

        return projects.Where(p => p.ProjectManagerEmployeeId == me || db.ProjectMembers.Any(m => m.ProjectId == p.Id && m.EmployeeId == me));
    }

    public async Task<ProjectAccess> GetAccessAsync(int projectId, CancellationToken cancellationToken = default)
    {
        var project = await db.Projects.AsNoTracking().Where(p => p.Id == projectId)
            .Select(p => new { p.ProjectManagerEmployeeId }).FirstOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return ProjectAccess.None;
        }

        var perms = await GetPermissionsAsync(cancellationToken);
        var visible = await (await VisibleProjectsAsync(cancellationToken)).AnyAsync(p => p.Id == projectId, cancellationToken);
        var me = currentUser.EmployeeId;
        var isManager = me.HasValue && project.ProjectManagerEmployeeId == me;
        var isMember = me.HasValue && await db.ProjectMembers.AnyAsync(m => m.ProjectId == projectId && m.EmployeeId == me && m.ReleasedOn == null, cancellationToken);

        return new ProjectAccess(
            Exists: true,
            CanView: visible,
            CanEdit: visible && (perms.Contains(P.Edit) || isManager),
            CanManage: visible && perms.Contains(P.Manage),
            CanAssignMembers: visible && (perms.Contains(P.AssignEmployees) || isManager),
            CanManageModules: visible && (perms.Contains(P.ManageModules) || isManager),
            CanManageTasks: visible && (perms.Contains(P.ManageTasks) || isManager),
            IsProjectManager: isManager,
            IsMember: isMember,
            CanViewDependencies: visible && (perms.Contains(P.ViewDependencies) || perms.Contains(P.ManageDependencies) || isManager),
            CanManageDependencies: visible && (perms.Contains(P.ManageDependencies) || isManager));
    }
}

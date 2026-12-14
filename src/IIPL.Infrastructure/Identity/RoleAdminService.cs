using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using IIPL.Infrastructure.Persistence;
using IIPL.Shared.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Infrastructure.Identity;

public sealed class RoleAdminService(AppDbContext db, RoleManager<ApplicationRole> roles, IPermissionService permissionService, IAuditService audit) : IRoleAdminService
{
    public async Task<IReadOnlyList<RoleDto>> ListAsync(CancellationToken cancellationToken = default)
    {
        var roleRows = await db.Roles.AsNoTracking().OrderBy(r => r.Name)
            .Select(r => new { r.Id, r.Name, r.Description, r.IsSystem, Users = db.UserRoles.Count(ur => ur.RoleId == r.Id) })
            .ToListAsync(cancellationToken);
        var perms = await db.RolePermissions.AsNoTracking().Select(rp => new { rp.RoleId, rp.Permission!.Name }).ToListAsync(cancellationToken);
        var byRole = perms.ToLookup(p => p.RoleId, p => p.Name);
        return roleRows.Select(r => new RoleDto(r.Id, r.Name!, r.Description, r.IsSystem, r.Users, byRole[r.Id].OrderBy(n => n).ToList())).ToList();
    }

    public async Task<Result<int>> CreateAsync(string name, string? description, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 100)
        {
            return Error.Validation("Role.InvalidName", "Role name is required (max 100 characters).");
        }

        if (await roles.RoleExistsAsync(name.Trim()))
        {
            return Error.Conflict("Role.Duplicate", "A role with this name already exists.");
        }

        var role = new ApplicationRole(name.Trim(), description?.Trim(), isSystem: false);
        var result = await roles.CreateAsync(role);
        if (!result.Succeeded)
        {
            return Error.Validation("Role.Invalid", string.Join(" ", result.Errors.Select(e => e.Description)));
        }

        await audit.WriteAsync("Role.Created", "Role", role.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), newValues: new { role.Name, role.Description }, cancellationToken: cancellationToken);
        return role.Id;
    }

    public async Task<Result> SetPermissionsAsync(int roleId, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken = default)
    {
        var role = await db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, cancellationToken);
        if (role is null)
        {
            return Error.NotFound("Role.NotFound", "Role not found.");
        }

        if (role.Name == SystemRoles.SuperAdministrator)
        {
            return Error.Validation("Role.Protected", "The Super Administrator role always has every permission.");
        }

        var all = await db.Permissions.ToDictionaryAsync(p => p.Name, p => p.Id, cancellationToken);
        var unknown = permissions.Where(p => !all.ContainsKey(p)).ToList();
        if (unknown.Count > 0)
        {
            return Error.Validation("Role.UnknownPermission", $"Unknown permission(s): {string.Join(", ", unknown)}");
        }

        var existing = await db.RolePermissions.Where(rp => rp.RoleId == roleId).Include(rp => rp.Permission).ToListAsync(cancellationToken);
        var before = existing.Select(e => e.Permission!.Name).OrderBy(n => n).ToList();
        db.RolePermissions.RemoveRange(existing.Where(e => !permissions.Contains(e.Permission!.Name)));
        foreach (var name in permissions.Except(before))
        {
            db.RolePermissions.Add(new RolePermission { RoleId = roleId, PermissionId = all[name] });
        }

        audit.Add("Role.PermissionsChanged", "Role", roleId.ToString(System.Globalization.CultureInfo.InvariantCulture), before, permissions.OrderBy(n => n).ToList());
        await db.SaveChangesAsync(cancellationToken);

        // Takes effect on the next request (FR-022, AC-15).
        permissionService.InvalidateCache();
        return Result.Success();
    }
}

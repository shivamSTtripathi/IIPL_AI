using System.Security.Claims;
using IIPL.Application.Abstractions;
using IIPL.Infrastructure.Identity;

namespace IIPL.Web.Infrastructure;

/// <summary>Per-request view helper: display name and effective permissions for navigation.</summary>
public sealed class UserContext(IHttpContextAccessor accessor, IPermissionService permissions, ICurrentUser currentUser)
{
    private IReadOnlySet<string>? _permissions;

    public string DisplayName => accessor.HttpContext?.User.FindFirstValue(CustomClaimTypes.DisplayName)
        ?? accessor.HttpContext?.User.Identity?.Name ?? "User";

    public string Initials
    {
        get
        {
            var parts = DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return string.Concat(parts.Take(2).Select(p => char.ToUpperInvariant(p[0])));
        }
    }

    public IEnumerable<string> Roles => accessor.HttpContext?.User.FindAll(ClaimTypes.Role).Select(c => c.Value) ?? [];

    public bool HasEmployeeProfile => currentUser.EmployeeId.HasValue;

    public async Task<bool> CanAsync(string permission)
    {
        if (currentUser.UserId is not { } userId)
        {
            return false;
        }

        _permissions ??= await permissions.GetPermissionsAsync(userId);
        return _permissions.Contains(permission);
    }
}

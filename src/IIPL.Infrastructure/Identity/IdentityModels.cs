using Microsoft.AspNetCore.Identity;

namespace IIPL.Infrastructure.Identity;

/// <summary>Login account. The employee profile links to it through Employee.UserId.</summary>
public sealed class ApplicationUser : IdentityUser<int>
{
    public string DisplayName { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? LastLoginUtc { get; set; }
}

public sealed class ApplicationRole : IdentityRole<int>
{
    public ApplicationRole() { }

    public ApplicationRole(string name, string? description, bool isSystem) : base(name)
    {
        Description = description;
        IsSystem = isSystem;
    }

    public string? Description { get; set; }

    /// <summary>Built-in roles cannot be deleted or renamed.</summary>
    public bool IsSystem { get; set; }
}

public sealed class Permission
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

public sealed class RolePermission
{
    public int RoleId { get; set; }
    public int PermissionId { get; set; }
    public Permission? Permission { get; set; }
}

/// <summary>Refresh token stored as a SHA-256 hash. Tokens of one login form a family for reuse detection.</summary>
public sealed class RefreshToken
{
    public long Id { get; set; }
    public int UserId { get; set; }
    public string TokenHash { get; set; } = string.Empty;
    public Guid FamilyId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime ExpiresAtUtc { get; set; }
    public DateTime? UsedAtUtc { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public string? RevokedReason { get; set; }
    public string? CreatedByIp { get; set; }

    public bool IsActive(DateTime nowUtc) => UsedAtUtc is null && RevokedAtUtc is null && ExpiresAtUtc > nowUtc;
}

public static class CustomClaimTypes
{
    public const string EmployeeId = "employee_id";
    public const string DisplayName = "display_name";
    public const string MustChangePassword = "must_change_password";
}

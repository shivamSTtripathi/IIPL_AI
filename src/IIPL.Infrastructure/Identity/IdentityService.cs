using IIPL.Application.Abstractions;
using IIPL.Infrastructure.Persistence;
using IIPL.Shared.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Infrastructure.Identity;

public sealed class IdentityService(UserManager<ApplicationUser> users, AppDbContext db, TimeProvider clock) : IIdentityService
{
    public async Task<Result<int>> CreateUserAsync(string userName, string email, string password, string displayName, IEnumerable<string> roles,
        bool mustChangePassword, CancellationToken cancellationToken = default)
    {
        var user = new ApplicationUser
        {
            UserName = userName,
            Email = email,
            EmailConfirmed = true,
            DisplayName = displayName,
            MustChangePassword = mustChangePassword,
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
            LockoutEnabled = true,
        };

        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            return ToError(created);
        }

        var roleResult = await users.AddToRolesAsync(user, roles.Distinct());
        return roleResult.Succeeded ? user.Id : ToError(roleResult);
    }

    public async Task<Result> SetRolesAsync(int userId, IEnumerable<string> roles, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Error.NotFound("User.NotFound", "Login account not found.");
        }

        var target = roles.Distinct().ToList();
        var current = await users.GetRolesAsync(user);
        var remove = await users.RemoveFromRolesAsync(user, current.Except(target));
        if (!remove.Succeeded)
        {
            return ToError(remove);
        }

        var add = await users.AddToRolesAsync(user, target.Except(current));
        if (!add.Succeeded)
        {
            return ToError(add);
        }

        await users.UpdateSecurityStampAsync(user);
        return Result.Success();
    }

    public async Task<Result> SetActiveAsync(int userId, bool isActive, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Error.NotFound("User.NotFound", "Login account not found.");
        }

        user.IsActive = isActive;
        var result = await users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            return ToError(result);
        }

        // Invalidates existing sign-in cookies at the next security-stamp check.
        await users.UpdateSecurityStampAsync(user);
        if (!isActive)
        {
            await RevokeRefreshTokensAsync(userId, "Account deactivated", cancellationToken);
        }

        return Result.Success();
    }

    public async Task<Result> ResetPasswordAsync(int userId, string newPassword, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Error.NotFound("User.NotFound", "Login account not found.");
        }

        var token = await users.GeneratePasswordResetTokenAsync(user);
        var result = await users.ResetPasswordAsync(user, token, newPassword);
        if (!result.Succeeded)
        {
            return ToError(result);
        }

        user.MustChangePassword = true;
        await users.UpdateAsync(user);
        await users.SetLockoutEndDateAsync(user, null);
        await RevokeRefreshTokensAsync(userId, "Password reset", cancellationToken);
        return Result.Success();
    }

    public async Task<UserAccountInfo?> GetAccountAsync(int userId, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null)
        {
            return null;
        }

        var roles = await users.GetRolesAsync(user);
        var locked = user.LockoutEnd.HasValue && user.LockoutEnd > clock.GetUtcNow();
        return new UserAccountInfo(user.Id, user.UserName ?? string.Empty, user.Email ?? string.Empty, user.IsActive, roles.OrderBy(r => r).ToList(), user.LastLoginUtc, locked);
    }

    public async Task<IReadOnlyList<string>> GetAllRoleNamesAsync(CancellationToken cancellationToken = default) =>
        await db.Roles.AsNoTracking().OrderBy(r => r.Name).Select(r => r.Name!).ToListAsync(cancellationToken);

    public async Task<Result> SetDisplayNameAsync(int userId, string displayName, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Error.NotFound("User.NotFound", "Login account not found.");
        }

        var name = displayName.Trim();
        if (name.Length > 150)
        {
            name = name[..150];
        }

        if (user.DisplayName == name)
        {
            return Result.Success();
        }

        user.DisplayName = name;
        var result = await users.UpdateAsync(user);
        return result.Succeeded ? Result.Success() : ToError(result);
    }

    public async Task<Result> UpdateSignInAsync(int userId, string userName, string email, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByIdAsync(userId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (user is null)
        {
            return Error.NotFound("User.NotFound", "Login account not found.");
        }

        var cleanUser = userName.Trim();
        var cleanEmail = email.Trim().ToLowerInvariant();
        var userNameChanged = !string.Equals(user.UserName, cleanUser, StringComparison.OrdinalIgnoreCase);

        if (userNameChanged)
        {
            var setName = await users.SetUserNameAsync(user, cleanUser);
            if (!setName.Succeeded)
            {
                return ToError(setName);
            }
        }

        if (!string.Equals(user.Email, cleanEmail, StringComparison.OrdinalIgnoreCase))
        {
            var setEmail = await users.SetEmailAsync(user, cleanEmail);
            if (!setEmail.Succeeded)
            {
                return ToError(setEmail);
            }

            user.EmailConfirmed = true;
            var saveEmail = await users.UpdateAsync(user);
            if (!saveEmail.Succeeded)
            {
                return ToError(saveEmail);
            }
        }

        if (userNameChanged)
        {
            await users.UpdateSecurityStampAsync(user);
            await RevokeRefreshTokensAsync(userId, "Username changed", cancellationToken);
        }

        return Result.Success();
    }

    private async Task RevokeRefreshTokensAsync(int userId, string reason, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now).SetProperty(t => t.RevokedReason, reason), cancellationToken);
    }

    private static Error ToError(IdentityResult result)
    {
        var errors = result.Errors.GroupBy(e => e.Code).ToDictionary(g => g.Key, g => g.Select(e => e.Description).ToArray());
        return Error.FromValidation(errors) with { Code = "Identity.Failed", Message = string.Join(" ", result.Errors.Select(e => e.Description)) };
    }
}

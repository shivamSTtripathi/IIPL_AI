using IIPL.Shared.Results;

namespace IIPL.Application.Abstractions;

public sealed record UserAccountInfo(int UserId, string UserName, string Email, bool IsActive, IReadOnlyList<string> Roles, DateTime? LastLoginUtc, bool IsLockedOut);

/// <summary>Login account operations (implemented with ASP.NET Core Identity).</summary>
public interface IIdentityService
{
    Task<Result<int>> CreateUserAsync(string userName, string email, string password, string displayName, IEnumerable<string> roles, bool mustChangePassword, CancellationToken cancellationToken = default);
    Task<Result> SetRolesAsync(int userId, IEnumerable<string> roles, CancellationToken cancellationToken = default);
    Task<Result> SetActiveAsync(int userId, bool isActive, CancellationToken cancellationToken = default);
    Task<Result> ResetPasswordAsync(int userId, string newPassword, CancellationToken cancellationToken = default);
    Task<UserAccountInfo?> GetAccountAsync(int userId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<string>> GetAllRoleNamesAsync(CancellationToken cancellationToken = default);
    /// <summary>Keeps the login account's display name (shown in the header and approval lists) in step with the employee's name.</summary>
    Task<Result> SetDisplayNameAsync(int userId, string displayName, CancellationToken cancellationToken = default);
    /// <summary>Updates the linked login account's username and/or email when an employee record is edited.</summary>
    Task<Result> UpdateSignInAsync(int userId, string userName, string email, CancellationToken cancellationToken = default);
}

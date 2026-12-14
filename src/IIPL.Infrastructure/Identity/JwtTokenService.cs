using System.IdentityModel.Tokens.Jwt;
using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using IIPL.Application.Abstractions;
using IIPL.Infrastructure.Persistence;
using IIPL.Shared.Results;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace IIPL.Infrastructure.Identity;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "IIPL.AttendanceMonitoring";
    public string Audience { get; set; } = "IIPL.AttendanceMonitoring.Clients";

    /// <summary>HMAC signing key (at least 32 characters). Must come from user secrets / environment, never source control.</summary>
    public string SigningKey { get; set; } = string.Empty;
    public int AccessTokenMinutes { get; set; } = 15;
    public int RefreshTokenDays { get; set; } = 14;
}

public sealed record TokenPair(string AccessToken, DateTime AccessTokenExpiresUtc, string RefreshToken, DateTime RefreshTokenExpiresUtc);

public interface IAuthTokenService
{
    Task<Result<TokenPair>> LoginAsync(string userName, string password, CancellationToken cancellationToken = default);
    Task<Result<TokenPair>> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default);
    Task RevokeAllAsync(int userId, CancellationToken cancellationToken = default);
}

/// <summary>JWT access tokens with rotating, hashed refresh tokens and reuse detection (FR-009, FR-010, SEC-010).</summary>
public sealed class JwtTokenService(
    AppDbContext db,
    UserManager<ApplicationUser> users,
    SignInManager<ApplicationUser> signIn,
    IOptions<JwtOptions> options,
    TimeProvider clock,
    ICurrentUser currentUser,
    IAuditService audit,
    ILogger<JwtTokenService> logger) : IAuthTokenService
{
    private static readonly Error InvalidCredentials = Error.Unauthorized("Auth.InvalidCredentials", "Invalid user name or password.");
    private static readonly Error InvalidRefresh = Error.Unauthorized("Auth.InvalidRefreshToken", "The refresh token is invalid or expired.");

    public async Task<Result<TokenPair>> LoginAsync(string userName, string password, CancellationToken cancellationToken = default)
    {
        var user = await users.FindByNameAsync(userName) ?? await users.FindByEmailAsync(userName);
        if (user is null)
        {
            await audit.WriteAsync("Auth.LoginFailed", "User", null, newValues: new { userName, Channel = "API" }, cancellationToken: cancellationToken);
            return InvalidCredentials;
        }

        if (!user.IsActive)
        {
            await audit.WriteAsync("Auth.LoginBlocked", "User", Id(user.Id), newValues: new { Reason = "Inactive", Channel = "API" }, userId: user.Id, userName: user.UserName, cancellationToken: cancellationToken);
            return InvalidCredentials;
        }

        var check = await signIn.CheckPasswordSignInAsync(user, password, lockoutOnFailure: true);
        if (!check.Succeeded)
        {
            await audit.WriteAsync(check.IsLockedOut ? "Auth.LockedOut" : "Auth.LoginFailed", "User", Id(user.Id), newValues: new { Channel = "API" },
                userId: user.Id, userName: user.UserName, cancellationToken: cancellationToken);
            return check.IsLockedOut ? Error.Unauthorized("Auth.LockedOut", "Account locked after repeated failed attempts. Try again later.") : InvalidCredentials;
        }

        user.LastLoginUtc = clock.GetUtcNow().UtcDateTime;
        await users.UpdateAsync(user);
        await audit.WriteAsync("Auth.LoginSucceeded", "User", Id(user.Id), newValues: new { Channel = "API" }, userId: user.Id, userName: user.UserName, cancellationToken: cancellationToken);
        return await IssueAsync(user, Guid.NewGuid(), cancellationToken);
    }

    public async Task<Result<TokenPair>> RefreshAsync(string refreshToken, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return InvalidRefresh;
        }

        var now = clock.GetUtcNow().UtcDateTime;
        var hash = Hash(refreshToken);
        var stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
        if (stored is null)
        {
            return InvalidRefresh;
        }

        if (stored.UsedAtUtc is not null || stored.RevokedAtUtc is not null)
        {
            // A rotated or revoked token was presented again: assume theft and revoke the whole family.
            logger.LogWarning("Refresh token reuse detected for user {UserId}, family {FamilyId}", stored.UserId, stored.FamilyId);
            await db.RefreshTokens.Where(t => t.FamilyId == stored.FamilyId && t.RevokedAtUtc == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now).SetProperty(t => t.RevokedReason, "Reuse detected"), cancellationToken);
            await audit.WriteAsync("Auth.RefreshTokenReuse", "User", Id(stored.UserId), userId: stored.UserId, cancellationToken: cancellationToken);
            return InvalidRefresh;
        }

        if (stored.ExpiresAtUtc <= now)
        {
            return InvalidRefresh;
        }

        var user = await users.FindByIdAsync(Id(stored.UserId));
        if (user is null || !user.IsActive)
        {
            return InvalidRefresh;
        }

        stored.UsedAtUtc = now;
        return await IssueAsync(user, stored.FamilyId, cancellationToken);
    }

    public async Task RevokeAllAsync(int userId, CancellationToken cancellationToken = default)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        await db.RefreshTokens.Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now).SetProperty(t => t.RevokedReason, "Revoked by user"), cancellationToken);
        await audit.WriteAsync("Auth.TokensRevoked", "User", Id(userId), cancellationToken: cancellationToken);
    }

    private async Task<TokenPair> IssueAsync(ApplicationUser user, Guid familyId, CancellationToken cancellationToken)
    {
        var o = options.Value;
        var now = clock.GetUtcNow().UtcDateTime;
        var employeeId = await db.Employees.AsNoTracking().Where(e => e.UserId == user.Id).Select(e => (int?)e.Id).FirstOrDefaultAsync(cancellationToken);
        var roles = await users.GetRolesAsync(user);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, Id(user.Id)),
            new(JwtRegisteredClaimNames.UniqueName, user.UserName ?? string.Empty),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(ClaimTypes.NameIdentifier, Id(user.Id)),
            new(ClaimTypes.Name, user.UserName ?? string.Empty),
        };
        if (employeeId.HasValue)
        {
            claims.Add(new Claim(CustomClaimTypes.EmployeeId, Id(employeeId.Value)));
        }

        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));

        var accessExpires = now.AddMinutes(o.AccessTokenMinutes);
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(o.SigningKey)), SecurityAlgorithms.HmacSha256);
        var jwt = new JwtSecurityToken(o.Issuer, o.Audience, claims, now, accessExpires, credentials);
        var accessToken = new JwtSecurityTokenHandler().WriteToken(jwt);

        var refresh = Convert.ToBase64String(RandomNumberGenerator.GetBytes(64));
        var refreshExpires = now.AddDays(o.RefreshTokenDays);
        db.RefreshTokens.Add(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = Hash(refresh),
            FamilyId = familyId,
            CreatedAtUtc = now,
            ExpiresAtUtc = refreshExpires,
            CreatedByIp = currentUser.IpAddress,
        });
        await db.SaveChangesAsync(cancellationToken);

        return new TokenPair(accessToken, accessExpires, refresh, refreshExpires);
    }

    private static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}

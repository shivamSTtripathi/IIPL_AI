using IIPL.API.Infrastructure;
using IIPL.Application.Abstractions;
using IIPL.Infrastructure.Identity;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace IIPL.API.Controllers;

public sealed record LoginRequest(string UserName, string Password);
public sealed record RefreshRequest(string RefreshToken);

/// <summary>Token issue, rotation and revocation.</summary>
[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(IAuthTokenService tokens, ICurrentUser currentUser) : ControllerBase
{
    /// <summary>Exchange credentials for an access token (15 min) and a refresh token.</summary>
    [AllowAnonymous, HttpPost("login"), EnableRateLimiting("login")]
    [ProducesResponseType<TokenPair>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken ct) =>
        this.ToActionResult(await tokens.LoginAsync(request.UserName?.Trim() ?? string.Empty, request.Password ?? string.Empty, ct));

    /// <summary>Rotate a refresh token. Reusing an old refresh token revokes the whole token family.</summary>
    [AllowAnonymous, HttpPost("refresh"), EnableRateLimiting("login")]
    [ProducesResponseType<TokenPair>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Refresh(RefreshRequest request, CancellationToken ct) =>
        this.ToActionResult(await tokens.RefreshAsync(request.RefreshToken ?? string.Empty, ct));

    /// <summary>Sign out everywhere: revokes all refresh tokens of the caller.</summary>
    [HttpPost("revoke")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Revoke(CancellationToken ct)
    {
        if (currentUser.UserId is not { } id)
        {
            return Unauthorized();
        }

        await tokens.RevokeAllAsync(id, ct);
        return NoContent();
    }
}

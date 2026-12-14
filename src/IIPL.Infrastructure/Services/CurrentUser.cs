using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using IIPL.Application.Abstractions;
using IIPL.Infrastructure.Identity;
using Microsoft.AspNetCore.Http;

namespace IIPL.Infrastructure.Services;

/// <summary>Reads the caller from the current HTTP request. Outside a request (background jobs) it is anonymous "system".</summary>
public sealed class CurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated ?? false;

    public int? UserId => ParseInt(Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ?? Principal?.FindFirstValue("sub"));

    public int? EmployeeId => ParseInt(Principal?.FindFirstValue(CustomClaimTypes.EmployeeId));

    public string? UserName => IsAuthenticated ? Principal!.FindFirstValue(ClaimTypes.Name) ?? Principal!.FindFirstValue("unique_name") : null;

    public string? IpAddress => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public string? UserAgent => accessor.HttpContext?.Request.Headers.UserAgent.ToString();

    public string? CorrelationId => Activity.Current?.TraceId.ToString() ?? accessor.HttpContext?.TraceIdentifier;

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;
}

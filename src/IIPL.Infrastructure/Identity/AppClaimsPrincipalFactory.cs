using System.Globalization;
using System.Security.Claims;
using IIPL.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace IIPL.Infrastructure.Identity;

/// <summary>Adds the employee id and display name to the sign-in cookie. Permissions are not stored in the cookie
/// so that permission changes apply immediately.</summary>
public sealed class AppClaimsPrincipalFactory(UserManager<ApplicationUser> userManager, RoleManager<ApplicationRole> roleManager,
    IOptions<IdentityOptions> options, AppDbContext db) : UserClaimsPrincipalFactory<ApplicationUser, ApplicationRole>(userManager, roleManager, options)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(ApplicationUser user)
    {
        var identity = await base.GenerateClaimsAsync(user);
        var employeeId = await db.Employees.AsNoTracking().Where(e => e.UserId == user.Id).Select(e => (int?)e.Id).FirstOrDefaultAsync();
        if (employeeId.HasValue)
        {
            identity.AddClaim(new Claim(CustomClaimTypes.EmployeeId, employeeId.Value.ToString(CultureInfo.InvariantCulture)));
        }

        identity.AddClaim(new Claim(CustomClaimTypes.DisplayName, string.IsNullOrWhiteSpace(user.DisplayName) ? user.UserName ?? string.Empty : user.DisplayName));
        if (user.MustChangePassword)
        {
            identity.AddClaim(new Claim(CustomClaimTypes.MustChangePassword, "true"));
        }

        return identity;
    }
}

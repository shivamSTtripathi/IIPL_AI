using IIPL.Application.Abstractions;
using IIPL.Domain.Leave;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

/// <summary>Infrastructure lookups the leave module needs that are outside IApplicationDbContext (identity tables, SQL sequence).</summary>
public interface ILeaveDirectory
{
    /// <summary>Next value of the leave application number sequence.</summary>
    Task<long> NextApplicationSequenceAsync(CancellationToken cancellationToken = default);

    /// <summary>Active login accounts whose roles grant <paramref name="permission"/>.</summary>
    Task<IReadOnlyList<int>> GetActiveUserIdsWithPermissionAsync(string permission, CancellationToken cancellationToken = default);

    Task<IReadOnlyDictionary<int, string>> GetUserDisplayNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default);
}

/// <summary>
/// Approval routing. Permission-driven (no role names): an applicant who can approve leave is routed one tier up, and a higher tier can
/// also decide lower-tier applications.
/// </summary>
public static class LeaveRouting
{
    public static LeaveRouteTier TierFor(IReadOnlySet<string> applicantPermissions)
    {
        ArgumentNullException.ThrowIfNull(applicantPermissions);
        return applicantPermissions.Contains(P.Leave.ApproveStandard) || applicantPermissions.Contains(P.Leave.ApproveEscalated)
            ? LeaveRouteTier.Escalated
            : LeaveRouteTier.Standard;
    }

    public static string PermissionFor(LeaveRouteTier tier) =>
        tier == LeaveRouteTier.Escalated ? P.Leave.ApproveEscalated : P.Leave.ApproveStandard;

    public static bool CanDecide(LeaveRouteTier tier, IReadOnlySet<string> deciderPermissions)
    {
        ArgumentNullException.ThrowIfNull(deciderPermissions);
        return tier == LeaveRouteTier.Escalated
            ? deciderPermissions.Contains(P.Leave.ApproveEscalated)
            : deciderPermissions.Contains(P.Leave.ApproveStandard) || deciderPermissions.Contains(P.Leave.ApproveEscalated);
    }

    /// <summary>Tiers the user may decide.</summary>
    public static IReadOnlyList<LeaveRouteTier> DecidableTiers(IReadOnlySet<string> deciderPermissions) =>
        [.. Enum.GetValues<LeaveRouteTier>().Where(t => CanDecide(t, deciderPermissions))];
}

/// <summary>Per-request helper: the caller, their permissions, today's IST date, settings and applicable holidays.</summary>
public sealed class LeaveAccess(IApplicationDbContext db, ICurrentUser currentUser, IPermissionService permissionService, TimeProvider clock)
{
    private IReadOnlySet<string>? _permissions;
    private LeaveSettings? _settings;

    public int? UserId => currentUser.UserId;
    public int? EmployeeId => currentUser.EmployeeId;
    public string? UserName => currentUser.UserName;
    public string? IpAddress => currentUser.IpAddress;

    public DateTime NowUtc => clock.GetUtcNow().UtcDateTime;

    /// <summary>Today in the organization's time zone (India Standard Time).</summary>
    public DateOnly Today => IndiaTime.DateOf(NowUtc);

    public async Task<IReadOnlySet<string>> PermissionsAsync(CancellationToken cancellationToken = default)
    {
        if (_permissions is null)
        {
            _permissions = currentUser.UserId is { } id
                ? await permissionService.GetPermissionsAsync(id, cancellationToken)
                : new HashSet<string>(StringComparer.Ordinal);
        }

        return _permissions;
    }

    public async Task<bool> HasAsync(string permission, CancellationToken cancellationToken = default) =>
        (await PermissionsAsync(cancellationToken)).Contains(permission);

    public Task<IReadOnlySet<string>> PermissionsOfAsync(int userId, CancellationToken cancellationToken = default) =>
        permissionService.GetPermissionsAsync(userId, cancellationToken);

    public async Task<LeaveSettings> SettingsAsync(CancellationToken cancellationToken = default) =>
        _settings ??= await db.LeaveSettings.AsNoTracking().FirstOrDefaultAsync(cancellationToken) ?? LeaveSettings.CreateDefault();

    /// <summary>
    /// Dates of non-optional holidays in [from, to] that apply to an employee of this branch/department. With no branch and
    /// department, only company-wide holidays are returned (organization calendar).
    /// </summary>
    public async Task<HashSet<DateOnly>> HolidayDatesAsync(DateOnly from, DateOnly to, int? branchId, int? departmentId,
        CancellationToken cancellationToken = default)
    {
        var holidays = await db.Holidays.AsNoTracking().Include(h => h.Scopes)
            .Where(h => h.Date >= from && h.Date <= to && !h.IsOptional)
            .ToListAsync(cancellationToken);
        return holidays
            .Where(h => departmentId is { } dep ? h.AppliesTo(branchId, dep) : h.IsCompanyWide)
            .Select(h => h.Date)
            .ToHashSet();
    }
}

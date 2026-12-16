using IIPL.Application.Abstractions;
using IIPL.Application.Organization;
using IIPL.Domain.Organization;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

/// <summary>An employee in the leave pickers: code, name and department only.</summary>
public sealed record LeaveEmployeeOption(int Id, string Code, string Name, string Department);

public sealed record LeaveLookupsDto(IReadOnlyList<LookupItem> Departments, IReadOnlyList<LookupItem> Branches, IReadOnlyList<LeaveEmployeeOption> Employees);

/// <summary>
/// Drop-down data for the HR leave screens (approval filters, recording leave on someone's behalf, balances, holiday scopes).
/// Only users who already work with other people's leave can read it.
/// </summary>
public interface ILeaveLookupService
{
    Task<Result<LeaveLookupsDto>> GetAsync(CancellationToken cancellationToken = default);
}

public sealed class LeaveLookupService(IApplicationDbContext db, LeaveAccess access) : ILeaveLookupService
{
    private static readonly string[] Allowed =
    [
        P.Leave.ViewAll, P.Leave.ApproveStandard, P.Leave.ApproveEscalated, P.Leave.RecordOnBehalf, P.Leave.ManageBalances,
        P.Leave.ManageHolidays, P.Leave.ManageTypes, P.Leave.ViewReports,
    ];

    public async Task<Result<LeaveLookupsDto>> GetAsync(CancellationToken cancellationToken = default)
    {
        var perms = await access.PermissionsAsync(cancellationToken);
        if (!Allowed.Any(perms.Contains))
        {
            return LeaveErrors.Forbidden;
        }

        var departments = await db.Departments.AsNoTracking().OrderBy(d => d.Name).Select(d => new LookupItem(d.Id, d.Name)).ToListAsync(cancellationToken);
        var branches = await db.Branches.AsNoTracking().OrderBy(b => b.Name).Select(b => new LookupItem(b.Id, b.Name)).ToListAsync(cancellationToken);
        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.Status != EmploymentStatus.Exited)
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName)
            .Select(e => new LeaveEmployeeOption(e.Id, e.EmployeeCode, (e.FirstName + " " + e.LastName).Trim(), e.Department!.Name))
            .ToListAsync(cancellationToken);
        return new LeaveLookupsDto(departments, branches, employees);
    }
}

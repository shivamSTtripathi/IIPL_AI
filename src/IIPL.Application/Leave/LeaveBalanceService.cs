using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Common;
using IIPL.Domain.Leave;
using IIPL.Domain.Organization;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

/// <summary>
/// Creates balances on first use and keeps allocations in line with the employee's policy. All changes go through the balance's
/// <see cref="LeaveBalance.Record"/> so every change has a ledger row. Callers save.
/// </summary>
public sealed class LeaveLedger(IApplicationDbContext db, LeaveAccess access)
{
    /// <summary>Returns the tracked balance of (employee, type, year), creating it and applying entitlement / carry-forward when needed.</summary>
    public async Task<LeaveBalance> GetOrCreateAsync(Employee employee, LeaveType type, int year, CancellationToken cancellationToken)
    {
        var balance = db.LeaveBalances.Local.FirstOrDefault(b => b.EmployeeId == employee.Id && b.LeaveTypeId == type.Id && b.Year == year)
            ?? await db.LeaveBalances.FirstOrDefaultAsync(b => b.EmployeeId == employee.Id && b.LeaveTypeId == type.Id && b.Year == year, cancellationToken);
        var isNew = balance is null;
        if (balance is null)
        {
            balance = new LeaveBalance(employee.Id, type.Id, year);
            db.LeaveBalances.Add(balance);
        }

        var today = access.Today;
        var asOf = year < today.Year ? new DateOnly(year, 12, 31) : year > today.Year ? new DateOnly(year, 1, 1) : today;
        var entitlement = await EntitlementAsync(employee.Id, type.Id, asOf, cancellationToken);
        if (entitlement is not null)
        {
            // Allocation only grows towards the policy target (monthly accrual tops up); reductions are manual debits with remarks.
            var target = entitlement.Value.Entitlement.EntitlementFor(year, asOf, employee.DateOfJoining, entitlement.Value.Prorate);
            if (target > balance.Allocated)
            {
                db.LeaveBalanceTransactions.Add(balance.Record(LeaveBalanceTransactionType.Allocation, target - balance.Allocated, null,
                    string.Create(CultureInfo.InvariantCulture, $"Entitlement for {year} as of {asOf:dd-MM-yyyy}"), null, access.NowUtc));
            }

            if (isNew && entitlement.Value.Entitlement.MaxCarryForwardDays > 0)
            {
                var previous = await db.LeaveBalances.AsNoTracking()
                    .FirstOrDefaultAsync(b => b.EmployeeId == employee.Id && b.LeaveTypeId == type.Id && b.Year == year - 1, cancellationToken);
                var carry = previous is null ? 0m : LeaveDays.RoundDownToHalf(Math.Min(previous.Remaining, entitlement.Value.Entitlement.MaxCarryForwardDays));
                if (carry > 0)
                {
                    db.LeaveBalanceTransactions.Add(balance.Record(LeaveBalanceTransactionType.CarryForward, carry, null,
                        string.Create(CultureInfo.InvariantCulture, $"Carried forward from {year - 1}"), null, access.NowUtc));
                }
            }
        }

        return balance;
    }

    /// <summary>True if the application holds a reservation that has not been released yet.</summary>
    public async Task<bool> HasOpenReservationAsync(int applicationId, CancellationToken cancellationToken)
    {
        var types = await TypesForAsync(applicationId, cancellationToken);
        return types.Contains(LeaveBalanceTransactionType.Reserve) && !types.Contains(LeaveBalanceTransactionType.ReleaseReserve);
    }

    /// <summary>True if the application's days were deducted and not restored.</summary>
    public async Task<bool> IsDeductedAsync(int applicationId, CancellationToken cancellationToken)
    {
        var types = await TypesForAsync(applicationId, cancellationToken);
        return types.Contains(LeaveBalanceTransactionType.Deduct) && !types.Contains(LeaveBalanceTransactionType.Restore);
    }

    private async Task<List<LeaveBalanceTransactionType>> TypesForAsync(int applicationId, CancellationToken cancellationToken) =>
        [.. db.LeaveBalanceTransactions.Local.Where(t => t.LeaveApplicationId == applicationId).Select(t => t.Type)
            .Union(await db.LeaveBalanceTransactions.AsNoTracking().Where(t => t.LeaveApplicationId == applicationId).Select(t => t.Type).ToListAsync(cancellationToken))];

    /// <summary>The employee's policy on <paramref name="asOf"/> (explicit assignment, else the default policy) and its entitlement for the type.</summary>
    private async Task<(LeavePolicyEntitlement Entitlement, bool Prorate)?> EntitlementAsync(int employeeId, int leaveTypeId, DateOnly asOf,
        CancellationToken cancellationToken)
    {
        var policyId = await db.EmployeeLeavePolicies.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.EffectiveFrom <= asOf && (a.EffectiveTo == null || a.EffectiveTo >= asOf))
            .OrderByDescending(a => a.EffectiveFrom).Select(a => (int?)a.LeavePolicyId).FirstOrDefaultAsync(cancellationToken)
            ?? await db.LeavePolicies.AsNoTracking().Where(p => p.IsDefault && p.IsActive).Select(p => (int?)p.Id).FirstOrDefaultAsync(cancellationToken);
        if (policyId is null)
        {
            return null;
        }

        var policy = await db.LeavePolicies.AsNoTracking().FirstAsync(p => p.Id == policyId, cancellationToken);
        var entitlement = await db.LeavePolicyEntitlements.AsNoTracking()
            .FirstOrDefaultAsync(e => e.LeavePolicyId == policyId && e.LeaveTypeId == leaveTypeId, cancellationToken);
        return entitlement is null ? null : (entitlement, policy.ProrateForNewJoiners);
    }
}

public interface ILeaveBalanceService
{
    /// <summary>An employee's balances for a year (own, or anyone with Leave.ViewAll / Leave.ManageBalances).</summary>
    Task<Result<LeaveBalanceSummaryDto>> GetSummaryAsync(int? employeeId, int year, CancellationToken cancellationToken = default);

    Task<Result<IReadOnlyList<BalanceTransactionDto>>> ListTransactionsAsync(int employeeId, int leaveTypeId, int year, CancellationToken cancellationToken = default);

    /// <summary>Manual credit or debit with mandatory remarks (Leave.ManageBalances, audited).</summary>
    Task<Result<LeaveBalanceDto>> AdjustAsync(BalanceAdjustmentInput input, CancellationToken cancellationToken = default);

    /// <summary>Creates / tops up the year's balances of every current employee from their policy. Returns the number of balances touched.</summary>
    Task<Result<int>> AllocateYearAsync(int year, CancellationToken cancellationToken = default);
}

public sealed class LeaveBalanceService(
    IApplicationDbContext db,
    LeaveAccess access,
    LeaveLedger ledger,
    IAuditService audit,
    IValidator<BalanceAdjustmentInput> adjustmentValidator) : ILeaveBalanceService
{
    public async Task<Result<LeaveBalanceSummaryDto>> GetSummaryAsync(int? employeeId, int year, CancellationToken cancellationToken = default)
    {
        var target = employeeId ?? access.EmployeeId;
        if (target is null)
        {
            return CommonErrors.NoEmployeeProfile;
        }

        if (!await CanViewAsync(target.Value, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (year is < 2000 or > 2100)
        {
            return LeaveErrors.Rule("Year is out of range.");
        }

        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == target, cancellationToken);
        if (employee is null)
        {
            return CommonErrors.NotFound(nameof(Employee), target);
        }

        var types = await db.LeaveTypes.Where(t => t.TracksBalance && t.IsActive).OrderBy(t => t.DisplayOrder).ThenBy(t => t.Name).ToListAsync(cancellationToken);
        var balances = await EnsureBalancesAsync(employee, types, year, cancellationToken);
        if (balances.IsFailure)
        {
            return balances.Error;
        }

        var unpaid = await db.LeaveApplicationDays.AsNoTracking()
            .Where(d => d.EmployeeId == employee.Id && d.IsActive && d.IsChargeable && d.Date.Year == year
                && db.LeaveApplications.Any(a => a.Id == d.LeaveApplicationId && a.Status == LeaveStatus.Approved
                    && db.LeaveTypes.Any(t => t.Id == a.LeaveTypeId && !t.TracksBalance)))
            .CountAsync(cancellationToken);

        var dtos = types.Select(t => ToDto(t, balances.Value[t.Id])).ToList();
        return new LeaveBalanceSummaryDto(employee.Id, employee.FullName, year, dtos, unpaid * 0.5m);
    }

    public async Task<Result<IReadOnlyList<BalanceTransactionDto>>> ListTransactionsAsync(int employeeId, int leaveTypeId, int year,
        CancellationToken cancellationToken = default)
    {
        if (!await CanViewAsync(employeeId, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        return await (from t in db.LeaveBalanceTransactions.AsNoTracking()
                      where t.EmployeeId == employeeId && t.LeaveTypeId == leaveTypeId && t.Year == year
                      orderby t.OccurredAtUtc descending, t.Id descending
                      select new BalanceTransactionDto(t.Id, t.Type, t.Days,
                          db.LeaveApplications.Where(a => a.Id == t.LeaveApplicationId).Select(a => a.ApplicationNumber).FirstOrDefault(),
                          t.Remarks, t.PerformedByUserId, t.OccurredAtUtc))
            .ToListAsync(cancellationToken);
    }

    public async Task<Result<LeaveBalanceDto>> AdjustAsync(BalanceAdjustmentInput input, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageBalances, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (await adjustmentValidator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        if (access.EmployeeId == input.EmployeeId)
        {
            return LeaveErrors.Rule("You cannot adjust your own leave balance.");
        }

        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == input.EmployeeId, cancellationToken);
        var type = await db.LeaveTypes.FirstOrDefaultAsync(t => t.Id == input.LeaveTypeId, cancellationToken);
        if (employee is null || type is null)
        {
            return CommonErrors.NotFound(employee is null ? nameof(Employee) : nameof(LeaveType), employee is null ? input.EmployeeId : input.LeaveTypeId);
        }

        if (!type.TracksBalance)
        {
            return LeaveErrors.NoBalanceForType;
        }

        try
        {
            return await db.ExecuteInTransactionAsync<Result<LeaveBalanceDto>>(async ct =>
            {
                var balance = await ledger.GetOrCreateAsync(employee, type, input.Year, ct);
                var before = new { balance.Allocated, balance.CarriedForward, balance.Adjusted, balance.Used, balance.Pending, balance.Remaining };
                var kind = input.IsCredit ? LeaveBalanceTransactionType.ManualCredit : LeaveBalanceTransactionType.ManualDebit;
                db.LeaveBalanceTransactions.Add(balance.Record(kind, input.Days, null, input.Remarks, access.UserId, access.NowUtc));
                audit.Add("LeaveBalance.Adjusted", nameof(LeaveBalance), $"{input.EmployeeId}:{input.LeaveTypeId}:{input.Year}", before,
                    new { input.IsCredit, input.Days, input.Remarks, balance.Adjusted, balance.Remaining });
                await db.SaveChangesAsync(ct);
                return ToDto(type, balance);
            }, cancellationToken);
        }
        catch (DomainException ex)
        {
            return LeaveErrors.Rule(ex.Message);
        }
        catch (DbUpdateException)
        {
            ClearTracker();
            return LeaveErrors.BalanceExists;
        }
    }

    public async Task<Result<int>> AllocateYearAsync(int year, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageBalances, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (year is < 2000 or > 2100)
        {
            return LeaveErrors.Rule("Year is out of range.");
        }

        var lastDay = new DateOnly(year, 12, 31);
        var employees = await db.Employees.Where(e => e.Status != EmploymentStatus.Exited && e.DateOfJoining <= lastDay).ToListAsync(cancellationToken);
        var types = await db.LeaveTypes.Where(t => t.TracksBalance && t.IsActive).ToListAsync(cancellationToken);
        var touched = 0;
        foreach (var employee in employees)
        {
            var result = await EnsureBalancesAsync(employee, types, year, cancellationToken);
            if (result.IsFailure)
            {
                return result.Error;
            }

            touched += result.Value.Count;
        }

        audit.Add("LeaveBalance.YearAllocated", nameof(LeaveBalance), year.ToString(CultureInfo.InvariantCulture), newValues: new { year, touched });
        await db.SaveChangesAsync(cancellationToken);
        return touched;
    }

    /// <summary>Creates missing balances (saved). A concurrent creation of the same balance is retried once by re-reading.</summary>
    private async Task<Result<Dictionary<int, LeaveBalance>>> EnsureBalancesAsync(Employee employee, IReadOnlyList<LeaveType> types, int year,
        CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var result = new Dictionary<int, LeaveBalance>();
                foreach (var type in types)
                {
                    result[type.Id] = await ledger.GetOrCreateAsync(employee, type, year, cancellationToken);
                }

                await db.SaveChangesAsync(cancellationToken);
                return result;
            }
            catch (DbUpdateException) when (attempt == 0)
            {
                ClearTracker();
                employee = await db.Employees.FirstAsync(e => e.Id == employee.Id, cancellationToken);
                types = await db.LeaveTypes.Where(t => types.Select(x => x.Id).Contains(t.Id)).ToListAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                return LeaveErrors.BalanceExists;
            }
        }
    }

    private async Task<bool> CanViewAsync(int employeeId, CancellationToken cancellationToken)
    {
        if (access.EmployeeId == employeeId && await access.HasAsync(P.Leave.Apply, cancellationToken))
        {
            return true;
        }

        var perms = await access.PermissionsAsync(cancellationToken);
        return perms.Contains(P.Leave.ViewAll) || perms.Contains(P.Leave.ManageBalances);
    }

    private void ClearTracker()
    {
        if (db is DbContext ctx)
        {
            ctx.ChangeTracker.Clear();
        }
    }

    internal static LeaveBalanceDto ToDto(LeaveType t, LeaveBalance b) =>
        new(t.Id, t.Code, t.Name, t.ColorHex, b.Year, b.Allocated, b.CarriedForward, b.Adjusted, b.TotalCredited, b.Used, b.Pending, b.Remaining);
}

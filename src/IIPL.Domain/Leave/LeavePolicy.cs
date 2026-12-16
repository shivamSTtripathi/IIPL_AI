using IIPL.Domain.Common;

namespace IIPL.Domain.Leave;

/// <summary>A named set of leave entitlements. Employees without an explicit assignment get the default policy.</summary>
public sealed class LeavePolicy : AuditableEntity
{
    private LeavePolicy() { }

    public LeavePolicy(string name, string? description, bool prorateForNewJoiners)
    {
        Update(name, description, prorateForNewJoiners);
        IsActive = true;
    }

    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public bool IsDefault { get; private set; }
    public bool IsActive { get; private set; }

    /// <summary>Employees who join during the year receive a share of the annual entitlement for the remaining months.</summary>
    public bool ProrateForNewJoiners { get; private set; }

    public void Update(string name, string? description, bool prorateForNewJoiners)
    {
        Name = Guard.Required(name, nameof(Name), 100);
        Description = Guard.Optional(description, nameof(Description), 300);
        ProrateForNewJoiners = prorateForNewJoiners;
    }

    public void MarkDefault(bool isDefault) => IsDefault = isDefault;

    public void SetActive(bool isActive)
    {
        if (!isActive && IsDefault)
        {
            throw new DomainException("The default leave policy cannot be deactivated. Make another policy the default first.");
        }

        IsActive = isActive;
    }
}

/// <summary>Days per year of one leave type under one policy.</summary>
public sealed class LeavePolicyEntitlement : AuditableEntity
{
    public const decimal MaxDays = 365m;

    private LeavePolicyEntitlement() { }

    public LeavePolicyEntitlement(int leavePolicyId, int leaveTypeId, decimal annualDays, AccrualMethod accrualMethod, decimal maxCarryForwardDays)
    {
        LeavePolicyId = leavePolicyId;
        LeaveTypeId = leaveTypeId;
        Update(annualDays, accrualMethod, maxCarryForwardDays);
    }

    public int LeavePolicyId { get; private set; }
    public int LeaveTypeId { get; private set; }
    public decimal AnnualDays { get; private set; }
    public AccrualMethod AccrualMethod { get; private set; }
    public decimal MaxCarryForwardDays { get; private set; }

    public void Update(decimal annualDays, AccrualMethod accrualMethod, decimal maxCarryForwardDays)
    {
        LeaveDays.EnsureValid(annualDays, nameof(AnnualDays), MaxDays);
        LeaveDays.EnsureValid(maxCarryForwardDays, nameof(MaxCarryForwardDays), MaxDays);
        if (!Enum.IsDefined(accrualMethod))
        {
            throw new DomainException("Unknown accrual method.");
        }

        AnnualDays = annualDays;
        AccrualMethod = accrualMethod;
        MaxCarryForwardDays = maxCarryForwardDays;
    }

    /// <summary>
    /// Days available for <paramref name="year"/> as of <paramref name="asOf"/>, for an employee who joined on <paramref name="dateOfJoining"/>.
    /// Joiners are prorated by whole remaining months (counting the joining month) when the policy says so; monthly accrual adds 1/12
    /// per month started. Results are rounded down to the nearest half day.
    /// </summary>
    public decimal EntitlementFor(int year, DateOnly asOf, DateOnly dateOfJoining, bool prorateForNewJoiners)
    {
        var firstMonth = 1;
        if (dateOfJoining.Year > year)
        {
            return 0m;
        }

        if (dateOfJoining.Year == year && prorateForNewJoiners)
        {
            firstMonth = dateOfJoining.Month;
        }

        var lastMonth = AccrualMethod == AccrualMethod.Monthly
            ? (asOf.Year < year ? 0 : asOf.Year > year ? 12 : asOf.Month)
            : 12;
        var months = Math.Max(0, lastMonth - firstMonth + 1);
        return LeaveDays.RoundDownToHalf(AnnualDays * months / 12m);
    }
}

/// <summary>Assigns a policy to one employee for a period. Ranges of one employee never overlap (checked by the service).</summary>
public sealed class EmployeeLeavePolicy : AuditableEntity
{
    private EmployeeLeavePolicy() { }

    public EmployeeLeavePolicy(int employeeId, int leavePolicyId, DateOnly effectiveFrom, DateOnly? effectiveTo)
    {
        if (effectiveTo.HasValue && effectiveTo.Value < effectiveFrom)
        {
            throw new DomainException("The end date must be on or after the start date.");
        }

        EmployeeId = employeeId;
        LeavePolicyId = leavePolicyId;
        EffectiveFrom = effectiveFrom;
        EffectiveTo = effectiveTo;
    }

    public int EmployeeId { get; private set; }
    public int LeavePolicyId { get; private set; }
    public DateOnly EffectiveFrom { get; private set; }
    public DateOnly? EffectiveTo { get; private set; }

    public bool Covers(DateOnly date) => EffectiveFrom <= date && (EffectiveTo is null || EffectiveTo.Value >= date);

    public void EndOn(DateOnly date)
    {
        if (date < EffectiveFrom)
        {
            throw new DomainException("The end date must be on or after the start date.");
        }

        EffectiveTo = date;
    }
}

/// <summary>Helpers for day quantities, which are always whole or half days.</summary>
public static class LeaveDays
{
    public static bool IsHalfStep(decimal days) => decimal.Remainder(days * 2m, 1m) == 0m;

    public static decimal RoundDownToHalf(decimal days) => Math.Floor(days * 2m) / 2m;

    public static void EnsureValid(decimal days, string name, decimal max)
    {
        if (days < 0 || days > max)
        {
            throw new DomainException($"{name} must be between 0 and {max}.");
        }

        if (!IsHalfStep(days))
        {
            throw new DomainException($"{name} must be in whole or half days.");
        }
    }

    public static void EnsurePositive(decimal days, string name)
    {
        if (days <= 0 || days > LeavePolicyEntitlement.MaxDays)
        {
            throw new DomainException($"{name} must be more than 0 and at most {LeavePolicyEntitlement.MaxDays}.");
        }

        if (!IsHalfStep(days))
        {
            throw new DomainException($"{name} must be in whole or half days.");
        }
    }
}

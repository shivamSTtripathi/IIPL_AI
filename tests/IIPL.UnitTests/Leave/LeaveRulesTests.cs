using IIPL.Application.Authorization;
using IIPL.Application.Leave;
using IIPL.Domain.Common;
using IIPL.Domain.Leave;
using IIPL.Domain.Organization;
using IIPL.Domain.Scheduling;

namespace IIPL.UnitTests.Leave;

public sealed class LeaveApplicationTests
{
    private const int ApplicantUser = 5;
    private const int ApplicantEmployee = 10;

    private static LeaveApplication NewApplication()
    {
        var plan = LeaveDayCalculator.Build(new(2026, 1, 22), LeaveSession.FullDay, new(2026, 1, 23), LeaveSession.FullDay, WeekDays.Sunday,
            new HashSet<DateOnly>(), true, true);
        return new LeaveApplication("LV-2026-000001", ApplicantEmployee, ApplicantUser, 1, new(2026, 1, 22), LeaveSession.FullDay,
            new(2026, 1, 23), LeaveSession.FullDay, plan, "Family function", null, null, LeaveRouteTier.Standard, ApplicantUser, DateTime.UtcNow);
    }

    [Fact]
    public void New_application_is_pending_with_active_days()
    {
        var app = NewApplication();
        Assert.Equal(LeaveStatus.Pending, app.Status);
        Assert.Equal(2m, app.ChargeableDays);
        Assert.Equal(4, app.Days.Count);
        Assert.All(app.Days, d => Assert.True(d.IsActive));
    }

    [Fact]
    public void Nobody_can_decide_their_own_application()
    {
        var app = NewApplication();
        Assert.Throws<DomainException>(() => app.Approve(ApplicantUser, null, null, DateTime.UtcNow));
        Assert.Throws<DomainException>(() => app.Approve(99, ApplicantEmployee, null, DateTime.UtcNow));
        Assert.Throws<DomainException>(() => app.Reject(ApplicantUser, null, "no", DateTime.UtcNow));
    }

    [Fact]
    public void An_application_is_decided_only_once()
    {
        var app = NewApplication();
        app.Approve(7, 11, "ok", DateTime.UtcNow);

        Assert.Equal(LeaveStatus.Approved, app.Status);
        Assert.Equal(7, app.DecidedByUserId);
        Assert.Throws<DomainException>(() => app.Approve(8, 12, null, DateTime.UtcNow));
        Assert.Throws<DomainException>(() => app.Reject(8, 12, "late", DateTime.UtcNow));
    }

    [Fact]
    public void Reject_needs_remarks_and_frees_the_dates()
    {
        var app = NewApplication();
        Assert.Throws<DomainException>(() => app.Reject(7, 11, " ", DateTime.UtcNow));

        app.Reject(7, 11, "Project deadline", DateTime.UtcNow);
        Assert.Equal(LeaveStatus.Rejected, app.Status);
        Assert.All(app.Days, d => Assert.False(d.IsActive));
    }

    [Fact]
    public void Override_turns_a_rejection_into_an_approval()
    {
        var app = NewApplication();
        app.Reject(7, 11, "Project deadline", DateTime.UtcNow);
        Assert.Throws<DomainException>(() => app.OverrideRejectedToApproved(1, null, "", DateTime.UtcNow));

        app.OverrideRejectedToApproved(1, null, "Approved by Super Admin", DateTime.UtcNow);
        Assert.Equal(LeaveStatus.Approved, app.Status);
        Assert.All(app.Days, d => Assert.True(d.IsActive));
    }

    [Fact]
    public void Cancelling_pending_and_approved_leave()
    {
        var pending = NewApplication();
        pending.CancelPending(ApplicantUser, "Plans changed", DateTime.UtcNow);
        Assert.Equal(LeaveStatus.Cancelled, pending.Status);
        Assert.All(pending.Days, d => Assert.False(d.IsActive));

        var approved = NewApplication();
        approved.Approve(7, 11, null, DateTime.UtcNow);
        Assert.Throws<DomainException>(() => approved.CancelPending(ApplicantUser, null, DateTime.UtcNow));
        Assert.Throws<DomainException>(() => approved.CancelApproved(7, 11, "", DateTime.UtcNow));
        approved.CancelApproved(7, 11, "Recalled to office", DateTime.UtcNow);
        Assert.Equal(LeaveStatus.Cancelled, approved.Status);
    }

    [Fact]
    public void Dates_with_no_chargeable_day_cannot_be_applied()
    {
        var sunday = LeaveDayCalculator.Build(new(2026, 1, 25), LeaveSession.FullDay, new(2026, 1, 25), LeaveSession.FullDay, WeekDays.Sunday,
            new HashSet<DateOnly>(), true, true);
        Assert.Throws<DomainException>(() => new LeaveApplication("LV-2026-000002", 1, 1, 1, new(2026, 1, 25), LeaveSession.FullDay,
            new(2026, 1, 25), LeaveSession.FullDay, sunday, "x", null, null, LeaveRouteTier.Standard, 1, DateTime.UtcNow));
    }
}

public sealed class LeaveBalanceTests
{
    [Fact]
    public void Ledger_keeps_the_totals()
    {
        var balance = new LeaveBalance(1, 1, 2026);
        balance.Record(LeaveBalanceTransactionType.Allocation, 12m, null, null, null, DateTime.UtcNow);
        balance.Record(LeaveBalanceTransactionType.CarryForward, 3m, null, null, null, DateTime.UtcNow);
        balance.Record(LeaveBalanceTransactionType.Reserve, 2m, 1, null, null, DateTime.UtcNow);
        Assert.Equal(13m, balance.Remaining);

        balance.Record(LeaveBalanceTransactionType.ReleaseReserve, 2m, 1, null, null, DateTime.UtcNow);
        var deduct = balance.Record(LeaveBalanceTransactionType.Deduct, 2m, 1, null, null, DateTime.UtcNow);
        Assert.Equal(2m, balance.Used);
        Assert.Equal(0m, balance.Pending);
        Assert.Equal(13m, balance.Remaining);
        Assert.Equal(LeaveBalanceTransactionType.Deduct, deduct.Type);

        balance.Record(LeaveBalanceTransactionType.Restore, 2m, 1, null, null, DateTime.UtcNow);
        balance.Record(LeaveBalanceTransactionType.ManualDebit, 0.5m, null, "Correction", 1, DateTime.UtcNow);
        Assert.Equal(14.5m, balance.Remaining);
    }

    [Fact]
    public void Invalid_ledger_entries_are_refused()
    {
        var balance = new LeaveBalance(1, 1, 2026);
        Assert.Throws<DomainException>(() => balance.Record(LeaveBalanceTransactionType.Allocation, -1m, null, null, null, DateTime.UtcNow));
        Assert.Throws<DomainException>(() => balance.Record(LeaveBalanceTransactionType.Allocation, 0.3m, null, null, null, DateTime.UtcNow));
        Assert.Throws<DomainException>(() => balance.Record(LeaveBalanceTransactionType.ReleaseReserve, 1m, 1, null, null, DateTime.UtcNow));
        Assert.Throws<DomainException>(() => balance.Record(LeaveBalanceTransactionType.Restore, 1m, 1, null, null, DateTime.UtcNow));
        Assert.Throws<DomainException>(() => balance.Record(LeaveBalanceTransactionType.ManualCredit, 1m, null, " ", 1, DateTime.UtcNow));
    }
}

public sealed class LeaveEntitlementTests
{
    [Fact]
    public void Upfront_entitlement_is_prorated_for_joiners()
    {
        var entitlement = new LeavePolicyEntitlement(1, 1, 12m, AccrualMethod.Upfront, 0m);

        Assert.Equal(12m, entitlement.EntitlementFor(2026, new(2026, 1, 1), new(2020, 5, 1), true));
        Assert.Equal(6m, entitlement.EntitlementFor(2026, new(2026, 7, 20), new(2026, 7, 15), true));
        Assert.Equal(12m, entitlement.EntitlementFor(2026, new(2026, 7, 20), new(2026, 7, 15), false));
        Assert.Equal(0m, entitlement.EntitlementFor(2026, new(2026, 7, 20), new(2027, 1, 1), true));
    }

    [Fact]
    public void Monthly_accrual_rounds_down_to_half_days()
    {
        var entitlement = new LeavePolicyEntitlement(1, 1, 10m, AccrualMethod.Monthly, 0m);

        Assert.Equal(1.5m, entitlement.EntitlementFor(2026, new(2026, 2, 10), new(2020, 1, 1), true));
        Assert.Equal(10m, entitlement.EntitlementFor(2026, new(2027, 1, 5), new(2020, 1, 1), true));
    }

    [Fact]
    public void Entitlements_are_whole_or_half_days()
    {
        Assert.Throws<DomainException>(() => new LeavePolicyEntitlement(1, 1, 1.25m, AccrualMethod.Upfront, 0m));
        Assert.Throws<DomainException>(() => new LeavePolicyEntitlement(1, 1, -1m, AccrualMethod.Upfront, 0m));
    }
}

public sealed class LeaveRoutingTests
{
    [Fact]
    public void Approvers_own_leave_goes_to_the_Super_Admin()
    {
        Assert.Equal(LeaveRouteTier.Standard, LeaveRouting.TierFor(new HashSet<string> { Permissions.Leave.Apply }));
        Assert.Equal(LeaveRouteTier.Escalated, LeaveRouting.TierFor(new HashSet<string> { Permissions.Leave.ApproveStandard }));
    }

    [Fact]
    public void Only_the_right_tier_can_decide()
    {
        var hr = new HashSet<string> { Permissions.Leave.ApproveStandard };
        var superAdmin = new HashSet<string> { Permissions.Leave.ApproveEscalated };

        Assert.True(LeaveRouting.CanDecide(LeaveRouteTier.Standard, hr));
        Assert.False(LeaveRouting.CanDecide(LeaveRouteTier.Escalated, hr));
        Assert.True(LeaveRouting.CanDecide(LeaveRouteTier.Escalated, superAdmin));
        Assert.True(LeaveRouting.CanDecide(LeaveRouteTier.Standard, superAdmin));
        Assert.False(LeaveRouting.CanDecide(LeaveRouteTier.Standard, new HashSet<string> { Permissions.Leave.Apply }));
    }
}

public sealed class BirthdayAndHolidayTests
{
    [Fact]
    public void Leap_day_birthdays_are_celebrated_on_28_February()
    {
        var dob = new DateOnly(2000, 2, 29);
        Assert.Equal(new DateOnly(2026, 2, 28), BirthdayCalendar.CelebrationDate(dob, 2026));
        Assert.Equal(new DateOnly(2028, 2, 29), BirthdayCalendar.CelebrationDate(dob, 2028));
        Assert.True(BirthdayCalendar.IsBirthday(dob, new(2026, 2, 28)));
        Assert.False(BirthdayCalendar.IsBirthday(dob, new(2028, 2, 28)));
    }

    [Fact]
    public void Greeting_quote_is_stable_for_an_employee_and_year()
    {
        var index = BirthdayCalendar.QuoteIndexFor(42, 2026);
        Assert.Equal(index, BirthdayCalendar.QuoteIndexFor(42, 2026));
        Assert.InRange(index, 0, BirthdayCalendar.Quotes.Count - 1);
        Assert.StartsWith("🎉 Happy Birthday, Asha!", BirthdayCalendar.Greeting("Asha", index), StringComparison.Ordinal);
    }

    [Fact]
    public void Holiday_scope_and_weekday()
    {
        var holiday = new Holiday(new(2026, 10, 2), "Gandhi Jayanti", null, HolidayCategory.National, false);
        Assert.Equal(2026, holiday.Year);
        Assert.Equal(DayOfWeek.Friday, holiday.DayOfWeek);
        Assert.True(holiday.AppliesTo(null, 3));

        holiday.SetScopes([(1, null)]);
        Assert.False(holiday.IsCompanyWide);
        Assert.True(holiday.AppliesTo(1, 3));
        Assert.False(holiday.AppliesTo(2, 3));
    }

    [Fact]
    public void Default_settings_and_application_number()
    {
        var settings = LeaveSettings.CreateDefault();
        Assert.Equal(WeekDays.Sunday, settings.OrganizationWeeklyOffDays);
        Assert.True(settings.PendingReservesBalance);
        Assert.Equal("LV-2026-000001", settings.FormatApplicationNumber(2026, 1));
        Assert.Throws<DomainException>(() => settings.Update((WeekDays)127, true, 5, ".pdf", "LV", true, 1));
        Assert.Throws<DomainException>(() => settings.Update(WeekDays.Sunday, true, 5, ".exe", "LV", true, 1));
    }
}

public sealed class EmployeeDateOfBirthTests
{
    private static Employee NewEmployee() =>
        new("IIPL-9999", "Asha", "Verma", "asha@tests.iipl.local", null, new(2026, 1, 1), 1, 1, null, EmploymentType.FullTime, 1, 1, null);

    [Fact]
    public void Valid_date_of_birth_is_stored()
    {
        var employee = NewEmployee();
        employee.SetDateOfBirth(new(1995, 8, 14), new(2026, 12, 16));
        Assert.Equal(new DateOnly(1995, 8, 14), employee.DateOfBirth);

        employee.SetDateOfBirth(null, new(2026, 12, 16));
        Assert.Null(employee.DateOfBirth);
    }

    [Theory]
    [InlineData(2026, 12, 16)] // today, not in the past
    [InlineData(1939, 12, 31)] // before 1940
    [InlineData(2010, 1, 2)] // under 18 on the joining date
    public void Invalid_date_of_birth_is_refused(int year, int month, int day)
    {
        var employee = NewEmployee();
        Assert.Throws<DomainException>(() => employee.SetDateOfBirth(new DateOnly(year, month, day), new(2026, 12, 16)));
    }
}

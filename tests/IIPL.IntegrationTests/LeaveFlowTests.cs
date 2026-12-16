using System.Security.Claims;
using IIPL.Application.Employees;
using IIPL.Application.Leave;
using IIPL.Domain.Leave;
using IIPL.Domain.Organization;
using IIPL.Infrastructure.Persistence;
using IIPL.Shared.Time;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace IIPL.IntegrationTests;

/// <summary>
/// Phase 2 backend checks for the leave module, run against the real test database through the application services.
/// Each actor gets its own DI scope with a signed-in principal, exactly as an HTTP request would.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class LeaveFlowTests(ApiFactory factory)
{
    private sealed record Actor(int UserId, int? EmployeeId, string Name);

    [Fact]
    public async Task Reference_data_is_seeded_and_2026_has_302_working_days()
    {
        var admin = await SuperAdminAsync();
        await using var scope = As(admin);

        var types = await scope.ServiceProvider.GetRequiredService<ILeaveConfigurationService>().ListTypesAsync();
        Assert.True(types.IsSuccess);
        Assert.Equal(["CL", "SL", "EL", "PL", "EML", "UL", "OTH"], types.Value.Select(t => t.Code));

        var holidays = await scope.ServiceProvider.GetRequiredService<IHolidayService>().ListAsync(2026);
        Assert.True(holidays.IsSuccess);
        Assert.Equal(11, holidays.Value.Count);
        Assert.Contains(holidays.Value, h => h.Date == new DateOnly(2026, 10, 2) && h.DayName == "Friday");

        var year = await scope.ServiceProvider.GetRequiredService<IWorkingDaysService>().GetYearAsync(2026);
        Assert.True(year.IsSuccess);
        Assert.Equal(302, year.Value.WorkingDays);
        Assert.Equal([26, 24, 23, 26, 26, 26, 27, 24, 26, 25, 23, 26], year.Value.Months.Select(m => m.WorkingDays));
    }

    [Fact]
    public async Task Apply_approve_reject_and_escalation_flow()
    {
        var admin = await SuperAdminAsync();
        var employee = await CreateEmployeeAsync("Employee");
        var colleague = await CreateEmployeeAsync("Employee");
        var hr = await CreateEmployeeAsync("HR Manager");
        var casualLeave = await GiveCasualLeaveAsync(admin, 12m);
        var (monday, tuesday) = NextWorkingPair(14);

        // The employee previews and applies for two days.
        LeaveSubmissionResult submitted;
        await using (var scope = As(employee))
        {
            var apps = scope.ServiceProvider.GetRequiredService<ILeaveApplicationService>();
            var request = new LeaveRequestInput(casualLeave, monday, LeaveSession.FullDay, tuesday, LeaveSession.FullDay, "Family function");

            var preview = await apps.PreviewAsync(request);
            Assert.True(preview.IsSuccess, preview.Error.Message);
            Assert.Equal(2m, preview.Value.ChargeableDays);
            Assert.Equal(LeaveRouteTier.Standard, preview.Value.RouteTier);

            var result = await apps.SubmitAsync(request);
            Assert.True(result.IsSuccess, result.Error.Message);
            submitted = result.Value;
            Assert.Equal(LeaveStatus.Pending, submitted.Status);
            Assert.StartsWith($"LV-{monday.Year}-", submitted.ApplicationNumber, StringComparison.Ordinal);

            // Pending leave holds the balance.
            var balance = await BalanceAsync(scope, casualLeave, monday.Year);
            Assert.Equal(12m, balance.TotalAllocated);
            Assert.Equal(2m, balance.Pending);
            Assert.Equal(10m, balance.Remaining);

            // Overlap (even a half day) is refused.
            var overlap = await apps.SubmitAsync(new LeaveRequestInput(casualLeave, tuesday, LeaveSession.SecondHalf, tuesday, LeaveSession.SecondHalf, "Again"));
            Assert.Equal("Leave.Overlap", overlap.Error.Code);

            // An employee cannot approve.
            var self = await scope.ServiceProvider.GetRequiredService<ILeaveApprovalService>().ApproveAsync(new LeaveDecisionInput(submitted.Id, null));
            Assert.True(self.IsFailure);
        }

        // Another employee cannot see it.
        await using (var scope = As(colleague))
        {
            var other = await scope.ServiceProvider.GetRequiredService<ILeaveApplicationService>().GetAsync(submitted.Id);
            Assert.Equal("Leave.NotVisible", other.Error.Code);
        }

        // HR approves; a second decision fails.
        await using (var scope = As(hr))
        {
            var approvals = scope.ServiceProvider.GetRequiredService<ILeaveApprovalService>();
            var approve = await approvals.ApproveAsync(new LeaveDecisionInput(submitted.Id, "Enjoy"));
            Assert.True(approve.IsSuccess, approve.Error.Message);

            var again = await approvals.ApproveAsync(new LeaveDecisionInput(submitted.Id, "Twice"));
            Assert.True(again.IsFailure);
            var reject = await approvals.RejectAsync(new LeaveDecisionInput(submitted.Id, "Too late"));
            Assert.True(reject.IsFailure);
        }

        await using (var scope = As(employee))
        {
            var balance = await BalanceAsync(scope, casualLeave, monday.Year);
            Assert.Equal(2m, balance.Used);
            Assert.Equal(0m, balance.Pending);
            Assert.Equal(10m, balance.Remaining);

            var detail = await scope.ServiceProvider.GetRequiredService<ILeaveApplicationService>().GetAsync(submitted.Id);
            Assert.True(detail.IsSuccess);
            Assert.Equal(LeaveStatus.Approved, detail.Value.Summary.Status);
        }

        // The ledger has exactly one reserve, one release and one deduction for the application.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var rows = await db.LeaveBalanceTransactions.AsNoTracking().Where(t => t.LeaveApplicationId == submitted.Id).Select(t => t.Type).ToListAsync();
            Assert.Equal(3, rows.Count);
            Assert.Contains(LeaveBalanceTransactionType.Reserve, rows);
            Assert.Contains(LeaveBalanceTransactionType.ReleaseReserve, rows);
            Assert.Contains(LeaveBalanceTransactionType.Deduct, rows);
        }

        // A rejected application gives the reserved days back and frees the dates.
        var (nextMonday, nextTuesday) = NextWorkingPair(28);
        int rejectedId;
        await using (var scope = As(employee))
        {
            var result = await scope.ServiceProvider.GetRequiredService<ILeaveApplicationService>()
                .SubmitAsync(new LeaveRequestInput(casualLeave, nextMonday, LeaveSession.FullDay, nextMonday, LeaveSession.FullDay, "Personal work"));
            Assert.True(result.IsSuccess, result.Error.Message);
            rejectedId = result.Value.Id;
        }

        await using (var scope = As(hr))
        {
            var approvals = scope.ServiceProvider.GetRequiredService<ILeaveApprovalService>();
            Assert.Equal("Leave.RemarksRequired", (await approvals.RejectAsync(new LeaveDecisionInput(rejectedId, " "))).Error.Code);
            var reject = await approvals.RejectAsync(new LeaveDecisionInput(rejectedId, "Release planned that day"));
            Assert.True(reject.IsSuccess, reject.Error.Message);
        }

        await using (var scope = As(employee))
        {
            var balance = await BalanceAsync(scope, casualLeave, nextMonday.Year);
            Assert.Equal(0m, balance.Pending);
            Assert.Equal(nextMonday.Year == monday.Year ? 10m : 12m, balance.Remaining);

            // The dates are free again.
            var retry = await scope.ServiceProvider.GetRequiredService<ILeaveApplicationService>()
                .SubmitAsync(new LeaveRequestInput(casualLeave, nextMonday, LeaveSession.FirstHalf, nextMonday, LeaveSession.FirstHalf, "Half day instead"));
            Assert.True(retry.IsSuccess, retry.Error.Message);
            Assert.Equal(0.5m, retry.Value.ChargeableDays);
        }

        // HR's own leave goes to the Super Admin: HR cannot approve it, the Super Admin can.
        int hrApplication;
        await using (var scope = As(hr))
        {
            var result = await scope.ServiceProvider.GetRequiredService<ILeaveApplicationService>()
                .SubmitAsync(new LeaveRequestInput(casualLeave, monday, LeaveSession.FullDay, monday, LeaveSession.FullDay, "Doctor visit"));
            Assert.True(result.IsSuccess, result.Error.Message);
            Assert.Equal(LeaveRouteTier.Escalated, result.Value.RouteTier);
            hrApplication = result.Value.Id;

            var own = await scope.ServiceProvider.GetRequiredService<ILeaveApprovalService>().ApproveAsync(new LeaveDecisionInput(hrApplication, null));
            Assert.True(own.IsFailure);
        }

        await using (var scope = As(admin))
        {
            var approve = await scope.ServiceProvider.GetRequiredService<ILeaveApprovalService>().ApproveAsync(new LeaveDecisionInput(hrApplication, "Approved"));
            Assert.True(approve.IsSuccess, approve.Error.Message);
        }
    }

    [Fact]
    public async Task Birthday_greetings_are_created_once_per_year()
    {
        var employee = await CreateEmployeeAsync("Employee");
        var today = IndiaTime.DateOf(TimeProvider.System.GetUtcNow().UtcDateTime);

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var entity = await db.Employees.SingleAsync(e => e.Id == employee.EmployeeId);
            entity.SetDateOfBirth(BirthdayDateFor(today), today);
            await db.SaveChangesAsync();
        }

        await using (var scope = As(employee))
        {
            var birthdays = scope.ServiceProvider.GetRequiredService<IBirthdayService>();
            Assert.True(await birthdays.EnsureTodayGreetingsAsync() >= 1);
            Assert.Equal(0, await birthdays.EnsureTodayGreetingsAsync());

            var list = await birthdays.ListAsync(today, today);
            Assert.True(list.IsSuccess);
            Assert.Contains(list.Value, b => b.EmployeeId == employee.EmployeeId && b.IsToday);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var key = $"bday:{today.Year}:{employee.EmployeeId}";
            Assert.Equal(1, await db.Notifications.CountAsync(n => n.DedupeKey == key));
        }
    }

    // ------------------------------------------------------------------ helpers

    private static DateOnly BirthdayDateFor(DateOnly today) =>
        today is { Month: 2, Day: 28 } && !DateTime.IsLeapYear(today.Year)
            ? new DateOnly(1996, 2, 28)
            : new DateOnly(1996, today.Month, today.Day);

    /// <summary>A Monday and Tuesday at least <paramref name="daysAhead"/> days away, in the same year and not on a holiday.</summary>
    private static (DateOnly Monday, DateOnly Tuesday) NextWorkingPair(int daysAhead)
    {
        var holidays = new HashSet<DateOnly> { new(2026, 1, 26), new(2026, 12, 25) };
        var date = IndiaTime.DateOf(TimeProvider.System.GetUtcNow().UtcDateTime).AddDays(daysAhead);
        while (date.DayOfWeek != DayOfWeek.Monday || date.Month == 12 && date.Day == 31 || holidays.Contains(date) || holidays.Contains(date.AddDays(1)))
        {
            date = date.AddDays(1);
        }

        return (date, date.AddDays(1));
    }

    private static async Task<LeaveBalanceDto> BalanceAsync(AsyncServiceScope scope, int leaveTypeId, int year)
    {
        var summary = await scope.ServiceProvider.GetRequiredService<ILeaveBalanceService>().GetSummaryAsync(null, year);
        Assert.True(summary.IsSuccess, summary.Error.Message);
        return summary.Value.Balances.Single(b => b.LeaveTypeId == leaveTypeId);
    }

    /// <summary>Sets 12 days of upfront Casual Leave on the default policy (idempotent) and returns the Casual Leave type id.</summary>
    private async Task<int> GiveCasualLeaveAsync(Actor admin, decimal days)
    {
        await using var scope = As(admin);
        var config = scope.ServiceProvider.GetRequiredService<ILeaveConfigurationService>();
        var types = (await config.ListTypesAsync()).Value;
        var cl = types.Single(t => t.Code == "CL").Id;
        var policy = (await config.ListPoliciesAsync()).Value.Single(p => p.IsDefault);
        var entitlements = policy.Entitlements
            .Select(e => new EntitlementInput(e.LeaveTypeId, e.LeaveTypeId == cl ? days : e.AnnualDays, AccrualMethod.Upfront, e.MaxCarryForwardDays))
            .ToList();
        if (entitlements.All(e => e.LeaveTypeId != cl))
        {
            entitlements.Add(new EntitlementInput(cl, days, AccrualMethod.Upfront, 0m));
        }

        var saved = await config.SavePolicyAsync(new LeavePolicyInput(policy.Id, policy.Name, policy.Description, policy.ProrateForNewJoiners, entitlements));
        Assert.True(saved.IsSuccess, saved.Error.Message);
        return cl;
    }

    private AsyncServiceScope As(Actor actor)
    {
        var scope = factory.Services.CreateAsyncScope();
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, actor.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture)), new(ClaimTypes.Name, actor.Name) };
        if (actor.EmployeeId is { } employeeId)
        {
            claims.Add(new Claim("employee_id", employeeId.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        // Set synchronously so the principal flows to the awaits that follow in the calling test.
        scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(claims, "Test")),
            RequestServices = scope.ServiceProvider,
        };
        return scope;
    }

    private async Task<Actor> SuperAdminAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == factory.AdminEmail);
        return new Actor(user.Id, null, user.DisplayName);
    }

    /// <summary>Onboards an employee through the real employee service, acting as the Super Admin (no HTTP sign-in, so the login rate limit is untouched).</summary>
    private async Task<Actor> CreateEmployeeAsync(string role)
    {
        var admin = await SuperAdminAsync();
        var email = $"leave.{Guid.NewGuid():N}@tests.iipl.local"[..40];
        await using (var scope = As(admin))
        {
            var employees = scope.ServiceProvider.GetRequiredService<IEmployeeService>();
            var lookups = await employees.GetLookupsAsync();
            var created = await employees.CreateAsync(new CreateEmployeeInput(
                new EmployeeInput("Leave", role.Replace(" ", string.Empty, StringComparison.Ordinal), email, null, new DateOnly(2026, 1, 1), EmploymentType.FullTime,
                    lookups.Departments[0].Id, lookups.Designations[0].Id, null, null, lookups.Shifts[0].Id, lookups.Policies[0].Id, lookups.Offices[0].Id),
                ApiFactory.NewPassword(), [role]));
            Assert.True(created.IsSuccess, created.Error.Message);
        }

        await using var lookup = factory.Services.CreateAsyncScope();
        var db = lookup.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        var employeeId = await db.Employees.AsNoTracking().Where(e => e.UserId == user.Id).Select(e => e.Id).SingleAsync();
        return new Actor(user.Id, employeeId, user.DisplayName);
    }
}

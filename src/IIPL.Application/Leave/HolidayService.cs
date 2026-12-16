using System.Globalization;
using FluentValidation;
using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Application.Notifications;
using IIPL.Domain.Common;
using IIPL.Domain.Leave;
using IIPL.Domain.Notifications;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

public interface IHolidayService
{
    /// <summary>Holiday list of a year. Every user with Leave.ViewCalendar can read it.</summary>
    Task<Result<IReadOnlyList<HolidayDto>>> ListAsync(int year, CancellationToken cancellationToken = default);

    Task<Result<HolidayDto>> GetAsync(int id, CancellationToken cancellationToken = default);
    Task<Result<int>> SaveAsync(HolidayInput input, CancellationToken cancellationToken = default);
    Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default);
}

/// <summary>Company holiday list (create/edit/delete need Leave.ManageHolidays; all changes audited).</summary>
public sealed class HolidayService(
    IApplicationDbContext db,
    LeaveAccess access,
    IAuditService audit,
    INotificationService notifications,
    IValidator<HolidayInput> validator) : IHolidayService
{
    public async Task<Result<IReadOnlyList<HolidayDto>>> ListAsync(int year, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ViewCalendar, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var holidays = await db.Holidays.AsNoTracking().Include(h => h.Scopes).Where(h => h.Year == year)
            .OrderBy(h => h.Date).ThenBy(h => h.Name).ToListAsync(cancellationToken);
        var names = await ScopeNamesAsync(holidays, cancellationToken);
        return holidays.Select(h => ToDto(h, names)).ToList();
    }

    public async Task<Result<HolidayDto>> GetAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ViewCalendar, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var holiday = await db.Holidays.AsNoTracking().Include(h => h.Scopes).FirstOrDefaultAsync(h => h.Id == id, cancellationToken);
        if (holiday is null)
        {
            return CommonErrors.NotFound(nameof(Holiday), id);
        }

        return ToDto(holiday, await ScopeNamesAsync([holiday], cancellationToken));
    }

    public async Task<Result<int>> SaveAsync(HolidayInput input, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageHolidays, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (await validator.ValidateToErrorAsync(input, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var name = input.Name.Trim();
        if (await db.Holidays.AnyAsync(h => h.Id != input.Id && h.Date == input.Date && h.Name == name, cancellationToken))
        {
            return LeaveErrors.DuplicateHoliday;
        }

        var scopes = (input.Scopes ?? []).Select(s => (s.BranchId, s.DepartmentId)).Distinct().ToList();
        if (await ValidateScopesAsync(scopes, cancellationToken) is { } scopeError)
        {
            return scopeError;
        }

        try
        {
            Holiday holiday;
            if (input.Id is { } id)
            {
                var existing = await db.Holidays.Include(h => h.Scopes).FirstOrDefaultAsync(h => h.Id == id, cancellationToken);
                if (existing is null)
                {
                    return CommonErrors.NotFound(nameof(Holiday), id);
                }

                holiday = existing;
                var old = new { holiday.Date, holiday.Name, holiday.Description, holiday.Category, holiday.IsOptional, Scopes = holiday.Scopes.Count };
                holiday.Update(input.Date, name, input.Description, input.Category, input.IsOptional);
                holiday.SetScopes(scopes);
                audit.Add("Holiday.Updated", nameof(Holiday), Id(id), old, input);
            }
            else
            {
                holiday = new Holiday(input.Date, name, input.Description, input.Category, input.IsOptional);
                holiday.SetScopes(scopes);
                db.Holidays.Add(holiday);
                audit.Add("Holiday.Created", nameof(Holiday), null, newValues: input);
            }

            await db.SaveChangesAsync(cancellationToken);

            // New-holiday announcement for upcoming company-wide holidays (trigger 8). One per holiday and date.
            if (input.Id is null && holiday.Date >= access.Today && holiday.IsCompanyWide)
            {
                var date = holiday.Date.ToString("dddd, dd MMMM yyyy", CultureInfo.InvariantCulture);
                await notifications.EnqueueAsync([new NotificationRequest(null, NotificationCategory.Holiday, "New company holiday",
                    $"{holiday.Name} on {date} has been added to the holiday list.", "/Holidays", $"holiday:{Id(holiday.Id)}:{holiday.Date:yyyyMMdd}",
                    IndiaTime.ToUtc(holiday.Date.AddDays(1), TimeOnly.MinValue))], cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }

            return holiday.Id;
        }
        catch (DomainException ex)
        {
            return LeaveErrors.Rule(ex.Message);
        }
    }

    public async Task<Result> DeleteAsync(int id, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ManageHolidays, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var holiday = await db.Holidays.FirstOrDefaultAsync(h => h.Id == id, cancellationToken);
        if (holiday is null)
        {
            return CommonErrors.NotFound(nameof(Holiday), id);
        }

        // Soft delete (interceptor), so history and earlier leave calculations stay explainable.
        db.Holidays.Remove(holiday);
        audit.Add("Holiday.Deleted", nameof(Holiday), Id(id), new { holiday.Date, holiday.Name });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private async Task<Error?> ValidateScopesAsync(IReadOnlyCollection<(int? BranchId, int? DepartmentId)> scopes, CancellationToken cancellationToken)
    {
        var branchIds = scopes.Where(s => s.BranchId.HasValue).Select(s => s.BranchId!.Value).Distinct().ToList();
        var departmentIds = scopes.Where(s => s.DepartmentId.HasValue).Select(s => s.DepartmentId!.Value).Distinct().ToList();
        if (branchIds.Count > 0 && await db.Branches.CountAsync(b => branchIds.Contains(b.Id), cancellationToken) != branchIds.Count)
        {
            return LeaveErrors.Rule("One of the selected branches does not exist.");
        }

        if (departmentIds.Count > 0 && await db.Departments.CountAsync(d => departmentIds.Contains(d.Id), cancellationToken) != departmentIds.Count)
        {
            return LeaveErrors.Rule("One of the selected departments does not exist.");
        }

        return null;
    }

    private async Task<(Dictionary<int, string> Branches, Dictionary<int, string> Departments)> ScopeNamesAsync(IReadOnlyCollection<Holiday> holidays,
        CancellationToken cancellationToken)
    {
        var branchIds = holidays.SelectMany(h => h.Scopes).Where(s => s.BranchId.HasValue).Select(s => s.BranchId!.Value).Distinct().ToList();
        var departmentIds = holidays.SelectMany(h => h.Scopes).Where(s => s.DepartmentId.HasValue).Select(s => s.DepartmentId!.Value).Distinct().ToList();
        var branches = branchIds.Count == 0 ? [] : await db.Branches.AsNoTracking().Where(b => branchIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        var departments = departmentIds.Count == 0 ? [] : await db.Departments.AsNoTracking().Where(d => departmentIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken);
        return (branches, departments);
    }

    private static HolidayDto ToDto(Holiday h, (Dictionary<int, string> Branches, Dictionary<int, string> Departments) names) =>
        new(h.Id, h.Date, h.Date.DayOfWeek.ToString(), CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(h.Date.Month), h.Year, h.Name, h.Description,
            h.Category, h.IsOptional,
            [.. h.Scopes.Select(s => new HolidayScopeDto(s.BranchId, s.BranchId is { } b ? names.Branches.GetValueOrDefault(b) : null,
                s.DepartmentId, s.DepartmentId is { } d ? names.Departments.GetValueOrDefault(d) : null))]);

    private static string Id(int id) => id.ToString(CultureInfo.InvariantCulture);
}

public interface IWorkingDaysService
{
    /// <summary>Month-by-month working days of a year, calculated from the database holiday list and the weekly-off setting.</summary>
    Task<Result<YearWorkingDaysDto>> GetYearAsync(int year, CancellationToken cancellationToken = default);

    Task<Result<MonthlyWorkingDays>> GetMonthAsync(int year, int month, CancellationToken cancellationToken = default);
}

/// <summary>Organization working-day calendar. Deliberately separate from attendance and from individual days worked.</summary>
public sealed class WorkingDaysService(LeaveAccess access) : IWorkingDaysService
{
    public async Task<Result<YearWorkingDaysDto>> GetYearAsync(int year, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ViewCalendar, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (year is < 2000 or > 2100)
        {
            return LeaveErrors.Rule("Year is out of range.");
        }

        var settings = await access.SettingsAsync(cancellationToken);
        var holidays = await access.HolidayDatesAsync(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), null, null, cancellationToken);
        return new YearWorkingDaysDto(year, settings.OrganizationWeeklyOffDays, WorkingDayCalculator.ForYear(year, settings.OrganizationWeeklyOffDays, holidays));
    }

    public async Task<Result<MonthlyWorkingDays>> GetMonthAsync(int year, int month, CancellationToken cancellationToken = default)
    {
        if (!await access.HasAsync(P.Leave.ViewCalendar, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        if (year is < 2000 or > 2100 || month is < 1 or > 12)
        {
            return LeaveErrors.Rule("Year or month is out of range.");
        }

        var settings = await access.SettingsAsync(cancellationToken);
        var first = new DateOnly(year, month, 1);
        var holidays = await access.HolidayDatesAsync(first, first.AddMonths(1).AddDays(-1), null, null, cancellationToken);
        return WorkingDayCalculator.ForMonth(year, month, settings.OrganizationWeeklyOffDays, holidays);
    }
}

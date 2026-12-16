using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Leave;
using IIPL.Domain.Organization;
using IIPL.Domain.Scheduling;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

/// <summary>One leave on one day. <see cref="Half"/> is null for a full day.</summary>
public sealed record CalendarLeaveDto(int ApplicationId, string ApplicationNumber, int EmployeeId, string EmployeeName, string LeaveType, string ColorHex,
    LeaveStatus Status, DayHalf? Half, bool IsChargeable, bool IsOwn);

public sealed record CalendarHolidayDto(string Name, HolidayCategory Category, bool IsOptional);

/// <summary>Only the name: the year of birth is never shown.</summary>
public sealed record CalendarBirthdayDto(int EmployeeId, string Name);

public sealed record CalendarDayDto(DateOnly Date, bool IsWeeklyOff, bool IsToday, IReadOnlyList<CalendarHolidayDto> Holidays,
    IReadOnlyList<CalendarBirthdayDto> Birthdays, IReadOnlyList<CalendarLeaveDto> Leaves);

public sealed record LeaveCalendarMonthDto(int Year, int Month, DateOnly Today, bool ShowsEveryone, bool CanSeeEveryone, WeekDays WeeklyOffDays,
    IReadOnlyList<CalendarDayDto> Days);

public interface ILeaveCalendarService
{
    /// <summary>
    /// A month of the unified calendar: weekly offs, holidays, birthdays and leave. Employees see their own pending, approved and
    /// rejected leave; holders of Leave.ViewAll or an approval permission may ask for everyone's pending and approved leave.
    /// </summary>
    Task<Result<LeaveCalendarMonthDto>> GetMonthAsync(int year, int month, bool everyone = false, CancellationToken cancellationToken = default);
}

public sealed class LeaveCalendarService(IApplicationDbContext db, LeaveAccess access) : ILeaveCalendarService
{
    public async Task<Result<LeaveCalendarMonthDto>> GetMonthAsync(int year, int month, bool everyone = false, CancellationToken cancellationToken = default)
    {
        var perms = await access.PermissionsAsync(cancellationToken);
        if (!perms.Contains(P.Leave.ViewCalendar) && !perms.Contains(P.Leave.Apply))
        {
            return LeaveErrors.CalendarForbidden;
        }

        if (year is < 2000 or > 2100 || month is < 1 or > 12)
        {
            return LeaveErrors.Rule("Year or month is out of range.");
        }

        var canSeeEveryone = perms.Contains(P.Leave.ViewAll) || perms.Contains(P.Leave.ApproveStandard) || perms.Contains(P.Leave.ApproveEscalated);
        var showEveryone = everyone && canSeeEveryone;
        var me = access.EmployeeId;
        var first = new DateOnly(year, month, 1);
        var last = first.AddMonths(1).AddDays(-1);

        // Weekly offs and holidays follow the viewer's own shift, branch and department; otherwise the organization calendar.
        var settings = await access.SettingsAsync(cancellationToken);
        var self = me is { } id
            ? await db.Employees.AsNoTracking().Where(e => e.Id == id).Select(e => new { e.ShiftId, e.BranchId, e.DepartmentId }).FirstOrDefaultAsync(cancellationToken)
            : null;
        var weeklyOff = self is null
            ? settings.OrganizationWeeklyOffDays
            : await db.Shifts.AsNoTracking().Where(s => s.Id == self.ShiftId).Select(s => (WeekDays?)s.WeeklyOffDays).FirstOrDefaultAsync(cancellationToken)
              ?? settings.OrganizationWeeklyOffDays;

        var holidays = (await db.Holidays.AsNoTracking().Include(h => h.Scopes).Where(h => h.Date >= first && h.Date <= last).ToListAsync(cancellationToken))
            .Where(h => showEveryone || self is null || h.AppliesTo(self.BranchId, self.DepartmentId))
            .ToList();

        var birthdays = (await db.Employees.AsNoTracking()
                .Where(e => e.DateOfBirth != null && e.Status != EmploymentStatus.Exited)
                .Select(e => new { e.Id, Name = (e.FirstName + " " + e.LastName).Trim(), Dob = e.DateOfBirth!.Value })
                .ToListAsync(cancellationToken))
            .Select(e => new { e.Id, e.Name, Date = BirthdayCalendar.CelebrationDate(e.Dob, year) })
            .Where(e => e.Date.Month == month)
            .ToList();

        var leaves = await LoadLeavesAsync(first, last, me, showEveryone, cancellationToken);

        var today = access.Today;
        var days = new List<CalendarDayDto>(last.Day);
        for (var d = first; d <= last; d = d.AddDays(1))
        {
            var date = d;
            days.Add(new CalendarDayDto(
                date,
                weeklyOff.Contains(date.DayOfWeek),
                date == today,
                [.. holidays.Where(h => h.Date == date).Select(h => new CalendarHolidayDto(h.Name, h.Category, h.IsOptional))],
                [.. birthdays.Where(b => b.Date == date).OrderBy(b => b.Name, StringComparer.OrdinalIgnoreCase).Select(b => new CalendarBirthdayDto(b.Id, b.Name))],
                [.. leaves.Where(l => l.Date == date).Select(l => l.Leave)]));
        }

        return new LeaveCalendarMonthDto(year, month, today, showEveryone, canSeeEveryone, weeklyOff, days);
    }

    private sealed record DayLeave(DateOnly Date, CalendarLeaveDto Leave);

    private async Task<List<DayLeave>> LoadLeavesAsync(DateOnly first, DateOnly last, int? me, bool everyone, CancellationToken cancellationToken)
    {
        if (me is null && !everyone)
        {
            return [];
        }

        // Own: pending, approved and rejected (rejected days are inactive, so they are read regardless of IsActive).
        // Everyone: only active days, i.e. pending and approved.
        var rows = await (from d in db.LeaveApplicationDays.AsNoTracking()
                          join a in db.LeaveApplications.AsNoTracking() on d.LeaveApplicationId equals a.Id
                          join e in db.Employees.IgnoreQueryFilters() on a.EmployeeId equals e.Id
                          join t in db.LeaveTypes.IgnoreQueryFilters() on a.LeaveTypeId equals t.Id
                          where d.Date >= first && d.Date <= last
                                && ((a.EmployeeId == me && a.Status != LeaveStatus.Cancelled)
                                    || (everyone && d.IsActive && (a.Status == LeaveStatus.Pending || a.Status == LeaveStatus.Approved)))
                          select new
                          {
                              d.Date, d.Half, d.IsChargeable, a.Id, a.ApplicationNumber, a.EmployeeId, Name = e.FirstName + " " + e.LastName,
                              Type = t.Name, t.ColorHex, a.Status,
                          })
            .ToListAsync(cancellationToken);

        return [.. rows
            .GroupBy(r => new { r.Date, r.Id })
            .Select(g =>
            {
                var x = g.First();
                DayHalf? half = g.Count() >= 2 ? null : x.Half;
                return new DayLeave(x.Date, new CalendarLeaveDto(x.Id, x.ApplicationNumber, x.EmployeeId, x.Name.Trim(), x.Type, x.ColorHex, x.Status, half,
                    g.Any(r => r.IsChargeable), x.EmployeeId == me));
            })
            .OrderBy(l => l.Date).ThenByDescending(l => l.Leave.IsOwn).ThenBy(l => l.Leave.EmployeeName, StringComparer.OrdinalIgnoreCase)];
    }
}

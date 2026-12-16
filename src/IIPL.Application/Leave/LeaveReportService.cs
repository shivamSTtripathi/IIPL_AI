using System.Globalization;
using IIPL.Application.Abstractions;
using IIPL.Application.ProjectReports;
using IIPL.Domain.Leave;
using IIPL.Shared.Results;
using Microsoft.EntityFrameworkCore;
using P = IIPL.Application.Authorization.Permissions;

namespace IIPL.Application.Leave;

public enum LeaveReportKind
{
    /// <summary>Every application in a date range, with status and decision.</summary>
    Register = 1,

    /// <summary>Each employee's balance per leave type for a year.</summary>
    Balances = 2,

    /// <summary>Leave days by department and leave type in a date range.</summary>
    DepartmentSummary = 3,

    /// <summary>The holiday list and month-by-month working days of a year.</summary>
    Holidays = 4,
}

public sealed record LeaveReportDefinition(LeaveReportKind Kind, string Slug, string Title, string Description, string Icon);

public static class LeaveReportCatalog
{
    public static readonly IReadOnlyList<LeaveReportDefinition> All =
    [
        new(LeaveReportKind.Register, "leave-register", "Leave register", "Every leave application in the period, with dates, days, status and decision.", "list"),
        new(LeaveReportKind.Balances, "leave-balances", "Leave balances", "Allocated, used, pending and remaining days per employee and leave type for a year.", "wallet"),
        new(LeaveReportKind.DepartmentSummary, "leave-by-department", "Leave by department", "Approved and pending leave days per department and leave type in the period.", "building-2"),
        new(LeaveReportKind.Holidays, "holidays-working-days", "Holidays and working days", "The holiday list and the working days of each month for a year.", "party-popper"),
    ];

    public static LeaveReportDefinition? Find(string slug) => All.FirstOrDefault(r => string.Equals(r.Slug, slug, StringComparison.OrdinalIgnoreCase));
}

public sealed record LeaveReportFilter(DateOnly? From = null, DateOnly? To = null, int? Year = null, int? DepartmentId = null, int? LeaveTypeId = null,
    LeaveStatus? Status = null);

/// <summary>Leave reports for HR, management and Super Admin (Leave.ViewReports). The same table feeds the page, Excel and CSV.</summary>
public interface ILeaveReportService
{
    Task<Result<ReportTable>> RunAsync(LeaveReportKind kind, LeaveReportFilter filter, CancellationToken cancellationToken = default);
}

public sealed class LeaveReportService(IApplicationDbContext db, LeaveAccess access, IWorkingDaysService workingDays) : ILeaveReportService
{
    private const int MaxRangeDays = 366;

    public async Task<Result<ReportTable>> RunAsync(LeaveReportKind kind, LeaveReportFilter filter, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if (!await access.HasAsync(P.Leave.ViewReports, cancellationToken))
        {
            return LeaveErrors.Forbidden;
        }

        var today = access.Today;
        var year = filter.Year ?? today.Year;
        var from = filter.From ?? new DateOnly(today.Year, today.Month, 1);
        var to = filter.To ?? from.AddMonths(1).AddDays(-1);
        if (kind is LeaveReportKind.Register or LeaveReportKind.DepartmentSummary && (to < from || to.DayNumber - from.DayNumber >= MaxRangeDays))
        {
            return LeaveErrors.Rule("Choose a period of up to one year, with the end on or after the start.");
        }

        if (year is < 2000 or > 2100)
        {
            return LeaveErrors.Rule("Year is out of range.");
        }

        var scope = await ScopeAsync(filter, cancellationToken);
        return kind switch
        {
            LeaveReportKind.Register => await RegisterAsync(from, to, filter, scope, cancellationToken),
            LeaveReportKind.Balances => await BalancesAsync(year, filter, scope, cancellationToken),
            LeaveReportKind.DepartmentSummary => await DepartmentSummaryAsync(from, to, filter, scope, cancellationToken),
            LeaveReportKind.Holidays => await HolidaysAsync(year, cancellationToken),
            _ => LeaveErrors.Rule("Unknown report."),
        };
    }

    private async Task<Result<ReportTable>> RegisterAsync(DateOnly from, DateOnly to, LeaveReportFilter f, List<string> scope, CancellationToken ct)
    {
        var query = db.LeaveApplications.AsNoTracking().Where(a => a.StartDate <= to && a.EndDate >= from);
        if (f.LeaveTypeId is { } type)
        {
            query = query.Where(a => a.LeaveTypeId == type);
        }

        if (f.Status is { } status)
        {
            query = query.Where(a => a.Status == status);
        }

        var rows = await (
            from a in query
            join e in db.Employees.IgnoreQueryFilters() on a.EmployeeId equals e.Id
            join d in db.Departments.IgnoreQueryFilters() on e.DepartmentId equals d.Id
            join t in db.LeaveTypes.IgnoreQueryFilters() on a.LeaveTypeId equals t.Id
            where f.DepartmentId == null || e.DepartmentId == f.DepartmentId
            orderby a.StartDate, e.FirstName
            select new
            {
                a.ApplicationNumber, e.EmployeeCode, Name = e.FirstName + " " + e.LastName, Department = d.Name, Type = t.Name, a.StartDate, a.StartSession,
                a.EndDate, a.EndSession, a.ChargeableDays, a.Status, a.RouteTier, a.SubmittedAtUtc, a.DecidedAtUtc, a.DecisionRemarks,
            }).ToListAsync(ct);

        scope.Insert(0, $"Period: {D(from)} to {D(to)}");
        return Table(LeaveReportKind.Register, scope,
            [
                new("Application"), new("Employee code"), new("Employee"), new("Department"), new("Leave type"), new("From", ReportValueKind.Date),
                new("From session"), new("To", ReportValueKind.Date), new("To session"), new("Leave days", ReportValueKind.Count), new("Status"),
                new("Approver"), new("Applied on", ReportValueKind.Date), new("Decided on", ReportValueKind.Date), new("Decision remarks"),
            ],
            [.. rows.Select(r => (IReadOnlyList<object?>)
            [
                r.ApplicationNumber, r.EmployeeCode, r.Name.Trim(), r.Department, r.Type, r.StartDate, Session(r.StartSession), r.EndDate, Session(r.EndSession),
                r.ChargeableDays, r.Status.ToString(), r.RouteTier == LeaveRouteTier.Escalated ? "Super Admin" : "HR",
                Shared.Time.IndiaTime.DateOf(r.SubmittedAtUtc), r.DecidedAtUtc is { } dec ? Shared.Time.IndiaTime.DateOf(dec) : null, r.DecisionRemarks,
            ])],
            ["Leave days leave out weekly offs and holidays when the leave type is set up that way.", "Applications overlapping the period are included in full."]);
    }

    private async Task<Result<ReportTable>> BalancesAsync(int year, LeaveReportFilter f, List<string> scope, CancellationToken ct)
    {
        var query = db.LeaveBalances.AsNoTracking().Where(b => b.Year == year);
        if (f.LeaveTypeId is { } type)
        {
            query = query.Where(b => b.LeaveTypeId == type);
        }

        var rows = await (
            from b in query
            join e in db.Employees.IgnoreQueryFilters() on b.EmployeeId equals e.Id
            join d in db.Departments.IgnoreQueryFilters() on e.DepartmentId equals d.Id
            join t in db.LeaveTypes.IgnoreQueryFilters() on b.LeaveTypeId equals t.Id
            where f.DepartmentId == null || e.DepartmentId == f.DepartmentId
            orderby e.FirstName, e.LastName, t.DisplayOrder
            select new { e.EmployeeCode, Name = e.FirstName + " " + e.LastName, Department = d.Name, Type = t.Name, b.Allocated, b.CarriedForward, b.Adjusted, b.Used, b.Pending })
            .ToListAsync(ct);

        scope.Insert(0, $"Year: {year.ToString(CultureInfo.InvariantCulture)}");
        return Table(LeaveReportKind.Balances, scope,
            [
                new("Employee code"), new("Employee"), new("Department"), new("Leave type"), new("Allocated", ReportValueKind.Count),
                new("Carried forward", ReportValueKind.Count), new("Adjusted", ReportValueKind.Count), new("Total", ReportValueKind.Count),
                new("Used", ReportValueKind.Count), new("Pending", ReportValueKind.Count), new("Remaining", ReportValueKind.Count),
            ],
            [.. rows.Select(r =>
            {
                var total = r.Allocated + r.CarriedForward + r.Adjusted;
                return (IReadOnlyList<object?>)
                [
                    r.EmployeeCode, r.Name.Trim(), r.Department, r.Type, r.Allocated, r.CarriedForward, r.Adjusted, total, r.Used, r.Pending, total - r.Used - r.Pending,
                ];
            })],
            ["Only leave types that use a balance are listed. Balances appear once HR allocates them for the year."]);
    }

    private async Task<Result<ReportTable>> DepartmentSummaryAsync(DateOnly start, DateOnly end, LeaveReportFilter f, List<string> scope, CancellationToken ct)
    {
        // Each day row is one half day, so days = rows / 2. Only active, chargeable rows count.
        var rows = await (
            from day in db.LeaveApplicationDays.AsNoTracking()
            where day.IsActive && day.IsChargeable && day.Date >= start && day.Date <= end
            join a in db.LeaveApplications on day.LeaveApplicationId equals a.Id
            where a.Status == LeaveStatus.Approved || a.Status == LeaveStatus.Pending
            join e in db.Employees.IgnoreQueryFilters() on a.EmployeeId equals e.Id
            join d in db.Departments.IgnoreQueryFilters() on e.DepartmentId equals d.Id
            join t in db.LeaveTypes.IgnoreQueryFilters() on a.LeaveTypeId equals t.Id
            where (f.DepartmentId == null || e.DepartmentId == f.DepartmentId) && (f.LeaveTypeId == null || a.LeaveTypeId == f.LeaveTypeId)
            group new { a.Status, a.EmployeeId } by new { Department = d.Name, Type = t.Name } into g
            orderby g.Key.Department, g.Key.Type
            select new
            {
                g.Key.Department,
                g.Key.Type,
                ApprovedHalves = g.Count(x => x.Status == LeaveStatus.Approved),
                PendingHalves = g.Count(x => x.Status == LeaveStatus.Pending),
                Employees = g.Select(x => x.EmployeeId).Distinct().Count(),
            }).ToListAsync(ct);

        scope.Insert(0, $"Period: {D(start)} to {D(end)}");
        return Table(LeaveReportKind.DepartmentSummary, scope,
            [new("Department"), new("Leave type"), new("Approved days", ReportValueKind.Count), new("Pending days", ReportValueKind.Count), new("Employees", ReportValueKind.Count)],
            [.. rows.Select(r => (IReadOnlyList<object?>)[r.Department, r.Type, r.ApprovedHalves * 0.5m, r.PendingHalves * 0.5m, r.Employees])],
            ["Only days inside the period are counted, so leave that crosses the period's edge is counted in part.", "Weekly offs and holidays that are not charged are left out."]);
    }

    private async Task<Result<ReportTable>> HolidaysAsync(int year, CancellationToken ct)
    {
        var holidays = await db.Holidays.AsNoTracking().Where(h => h.Date.Year == year).OrderBy(h => h.Date)
            .Select(h => new { h.Date, h.Name, h.Category, h.IsOptional, Scoped = db.HolidayScopes.Any(s => s.HolidayId == h.Id) }).ToListAsync(ct);
        var days = await workingDays.GetYearAsync(year, ct);
        var months = days.IsSuccess ? days.Value.Months : [];
        var rows = holidays.Select(h => (IReadOnlyList<object?>)[h.Date, h.Date.DayOfWeek.ToString(), h.Name, h.Category.ToString(), h.IsOptional, h.Scoped ? "Some branches or departments" : "Everyone"]).ToList();
        var notes = new List<string> { "Working days by month (organisation-wide holidays, weekly off from Leave settings):" };
        notes.AddRange(months.Select(m => $"{CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m.Month)}: {m.WorkingDays} working day(s), {m.WeeklyOffDays} weekly off(s), {m.Holidays} holiday(s)"));
        if (days.IsSuccess)
        {
            notes.Add($"Year {year}: {days.Value.WorkingDays} working days out of {days.Value.CalendarDays}.");
        }

        return Table(LeaveReportKind.Holidays, [$"Year: {year.ToString(CultureInfo.InvariantCulture)}"],
            [new("Date", ReportValueKind.Date), new("Day"), new("Holiday"), new("Category"), new("Optional", ReportValueKind.YesNo), new("Applies to")],
            rows, notes);
    }

    private async Task<List<string>> ScopeAsync(LeaveReportFilter f, CancellationToken ct)
    {
        var scope = new List<string>();
        if (f.DepartmentId is { } dep)
        {
            scope.Add("Department: " + (await db.Departments.AsNoTracking().Where(d => d.Id == dep).Select(d => d.Name).FirstOrDefaultAsync(ct) ?? "?"));
        }

        if (f.LeaveTypeId is { } type)
        {
            scope.Add("Leave type: " + (await db.LeaveTypes.AsNoTracking().Where(t => t.Id == type).Select(t => t.Name).FirstOrDefaultAsync(ct) ?? "?"));
        }

        if (f.Status is { } status)
        {
            scope.Add("Status: " + status);
        }

        return scope;
    }

    private ReportTable Table(LeaveReportKind kind, IReadOnlyList<string> filters, IReadOnlyList<ReportColumn> columns, IReadOnlyList<IReadOnlyList<object?>> rows,
        IReadOnlyList<string> notes)
    {
        var def = LeaveReportCatalog.All.First(r => r.Kind == kind);
        return new ReportTable(def.Title, def.Description, filters, columns, rows, notes, access.NowUtc);
    }

    private static string D(DateOnly d) => d.ToString("dd-MMM-yyyy", CultureInfo.InvariantCulture);

    private static string Session(LeaveSession s) => s switch
    {
        LeaveSession.FirstHalf => "First half",
        LeaveSession.SecondHalf => "Second half",
        _ => "Full day",
    };
}

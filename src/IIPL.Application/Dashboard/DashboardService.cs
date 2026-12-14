using IIPL.Application.Abstractions;
using IIPL.Application.Common;
using IIPL.Domain.Attendance;
using IIPL.Domain.Field;
using IIPL.Domain.Organization;
using IIPL.Shared.Results;
using IIPL.Shared.Time;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Dashboard;

public sealed record DashboardSummaryDto(
    DateOnly Date,
    bool IsToday,
    string ScopeLabel,
    int TotalEmployees,
    int Present,
    int Absent,
    int NotYetCheckedIn,
    int Late,
    int HalfDay,
    int CurrentlyInOffice,
    int CurrentlyInField,
    int OnWeeklyOff,
    int PendingApprovals,
    int FlaggedForReview);

public sealed record DepartmentStatDto(int DepartmentId, string Department, int Total, int Present, int Late, int Absent);

public sealed record TrendPointDto(DateOnly Date, int Present, int Late, int Absent, int FieldDuty);

public sealed record LiveActivityRow(
    int EmployeeId,
    string EmployeeName,
    string EmployeeCode,
    string Department,
    string Designation,
    string Status,
    DateTime? CheckInUtc,
    DateTime? CheckOutUtc,
    DateTime? LastActivityUtc,
    bool IsCheckedIn,
    AttendanceMethod? Method,
    GeofenceStatus? LastGeofenceStatus,
    decimal? LastDistanceMeters,
    bool HasRiskFlags,
    string? FieldAssignment,
    int WorkedMinutes,
    int LateMinutes);

public sealed record LiveActivityFilter(int? DepartmentId, string? Status, AttendanceMethod? Method, string? Search);

public interface IDashboardService
{
    Task<Result<DashboardSummaryDto>> GetSummaryAsync(DateOnly? date, int? departmentId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<DepartmentStatDto>>> GetDepartmentStatsAsync(DateOnly? date, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<TrendPointDto>>> GetTrendAsync(int days, int? departmentId, CancellationToken cancellationToken = default);
    Task<Result<IReadOnlyList<LiveActivityRow>>> GetLiveActivityAsync(DateOnly? date, LiveActivityFilter filter, CancellationToken cancellationToken = default);
}

/// <summary>Management dashboard read models (SRS 3.10). All queries are limited to the caller's data scope.</summary>
public sealed class DashboardService(IApplicationDbContext db, IDataScopeService dataScope, TimeProvider clock) : IDashboardService
{
    private static readonly AttendanceStatus[] AttendedStatuses =
    [
        AttendanceStatus.Present, AttendanceStatus.Late, AttendanceStatus.HalfDay, AttendanceStatus.FieldDuty,
        AttendanceStatus.WorkFromHome, AttendanceStatus.Incomplete,
    ];

    public async Task<Result<DashboardSummaryDto>> GetSummaryAsync(DateOnly? date, int? departmentId, CancellationToken cancellationToken = default)
    {
        var scoped = await ScopedEmployeesAsync(cancellationToken);
        if (scoped is null)
        {
            return CommonErrors.OutOfScope;
        }

        var (employees, label) = scoped.Value;
        var day = date ?? Today();
        var isToday = day == Today();
        if (departmentId is { } dep)
        {
            employees = employees.Where(e => e.DepartmentId == dep);
        }

        var active = employees.Where(e => e.DateOfJoining <= day
            && (e.Status == EmploymentStatus.Active || e.Status == EmploymentStatus.Probation || e.Status == EmploymentStatus.Notice));

        var rows = await active
            .Select(e => new
            {
                WeeklyOff = db.Shifts.Where(s => s.Id == e.ShiftId).Select(s => s.WeeklyOffDays).FirstOrDefault(),
                Record = db.AttendanceRecords.Where(r => r.AttendanceDate == day && r.EmployeeId == e.Id)
                    .Select(r => new { r.Status, r.OpenSessionStartUtc, r.PrimaryMethod, r.HasRiskFlags, r.FirstCheckInUtc })
                    .FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var total = rows.Count;
        var attended = rows.Where(r => r.Record?.FirstCheckInUtc != null).ToList();
        var isOff = rows.Where(r => r.Record?.FirstCheckInUtc == null && Domain.Scheduling.WeekDaysExtensions.Contains(r.WeeklyOff, day.DayOfWeek)).ToList();
        var noAttendance = rows.Where(r => r.Record?.FirstCheckInUtc == null && !Domain.Scheduling.WeekDaysExtensions.Contains(r.WeeklyOff, day.DayOfWeek)).ToList();

        // Today, an employee without attendance is "not yet checked in"; once the day is over they are absent.
        var absent = isToday ? noAttendance.Count(r => r.Record?.Status == AttendanceStatus.Absent) : noAttendance.Count;
        var notYet = isToday ? noAttendance.Count - absent : 0;

        var ids = active.Select(e => e.Id);
        var openFieldVisits = await db.FieldVisits.AsNoTracking()
            .CountAsync(v => v.CheckOutUtc == null && ids.Contains(v.EmployeeId), cancellationToken);
        var pending = await db.FieldVisits.AsNoTracking()
            .CountAsync(v => v.CheckOutUtc != null && v.ReviewStatus == VisitReviewStatus.Pending && ids.Contains(v.EmployeeId), cancellationToken);

        return new DashboardSummaryDto(
            day,
            isToday,
            label,
            total,
            attended.Count,
            absent,
            notYet,
            attended.Count(r => r.Record!.Status == AttendanceStatus.Late),
            attended.Count(r => r.Record!.Status == AttendanceStatus.HalfDay),
            isToday ? attended.Count(r => r.Record!.OpenSessionStartUtc != null && r.Record.PrimaryMethod == AttendanceMethod.OfficeGps) : 0,
            isToday ? openFieldVisits : attended.Count(r => r.Record!.Status == AttendanceStatus.FieldDuty),
            isOff.Count,
            pending,
            attended.Count(r => r.Record!.HasRiskFlags));
    }

    public async Task<Result<IReadOnlyList<DepartmentStatDto>>> GetDepartmentStatsAsync(DateOnly? date, CancellationToken cancellationToken = default)
    {
        var scoped = await ScopedEmployeesAsync(cancellationToken);
        if (scoped is null)
        {
            return CommonErrors.OutOfScope;
        }

        var day = date ?? Today();
        var employees = scoped.Value.Employees.Where(e => e.DateOfJoining <= day
            && (e.Status == EmploymentStatus.Active || e.Status == EmploymentStatus.Probation || e.Status == EmploymentStatus.Notice));

        var rows = await employees
            .Select(e => new
            {
                e.DepartmentId,
                Department = e.Department!.Name,
                Status = db.AttendanceRecords.Where(r => r.EmployeeId == e.Id && r.AttendanceDate == day).Select(r => (AttendanceStatus?)r.Status).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var isPast = day < Today();
        return rows.GroupBy(r => new { r.DepartmentId, r.Department })
            .Select(g => new DepartmentStatDto(
                g.Key.DepartmentId,
                g.Key.Department,
                g.Count(),
                g.Count(r => r.Status.HasValue && AttendedStatuses.Contains(r.Status.Value)),
                g.Count(r => r.Status == AttendanceStatus.Late),
                g.Count(r => r.Status == AttendanceStatus.Absent || (isPast && r.Status is null))))
            .OrderBy(d => d.Department)
            .ToList();
    }

    public async Task<Result<IReadOnlyList<TrendPointDto>>> GetTrendAsync(int days, int? departmentId, CancellationToken cancellationToken = default)
    {
        var scoped = await ScopedEmployeesAsync(cancellationToken);
        if (scoped is null)
        {
            return CommonErrors.OutOfScope;
        }

        days = Math.Clamp(days, 7, 90);
        var to = Today();
        var from = to.AddDays(-(days - 1));
        var employees = scoped.Value.Employees;
        if (departmentId is { } dep)
        {
            employees = employees.Where(e => e.DepartmentId == dep);
        }

        var ids = employees.Select(e => e.Id);
        var grouped = await db.AttendanceRecords.AsNoTracking()
            .Where(r => r.AttendanceDate >= from && r.AttendanceDate <= to && ids.Contains(r.EmployeeId))
            .GroupBy(r => new { r.AttendanceDate, r.Status })
            .Select(g => new { g.Key.AttendanceDate, g.Key.Status, Count = g.Count() })
            .ToListAsync(cancellationToken);

        var points = new List<TrendPointDto>();
        for (var d = from; d <= to; d = d.AddDays(1))
        {
            var dayRows = grouped.Where(x => x.AttendanceDate == d).ToList();
            points.Add(new TrendPointDto(
                d,
                dayRows.Where(x => AttendedStatuses.Contains(x.Status)).Sum(x => x.Count),
                dayRows.Where(x => x.Status == AttendanceStatus.Late).Sum(x => x.Count),
                dayRows.Where(x => x.Status == AttendanceStatus.Absent).Sum(x => x.Count),
                dayRows.Where(x => x.Status == AttendanceStatus.FieldDuty).Sum(x => x.Count)));
        }

        return points;
    }

    public async Task<Result<IReadOnlyList<LiveActivityRow>>> GetLiveActivityAsync(DateOnly? date, LiveActivityFilter filter, CancellationToken cancellationToken = default)
    {
        var scoped = await ScopedEmployeesAsync(cancellationToken);
        if (scoped is null)
        {
            return CommonErrors.OutOfScope;
        }

        var day = date ?? Today();
        var isToday = day == Today();
        var employees = scoped.Value.Employees.Where(e => e.DateOfJoining <= day
            && (e.Status == EmploymentStatus.Active || e.Status == EmploymentStatus.Probation || e.Status == EmploymentStatus.Notice));
        if (filter.DepartmentId is { } dep)
        {
            employees = employees.Where(e => e.DepartmentId == dep);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var s = filter.Search.Trim();
            employees = employees.Where(e => e.FirstName.Contains(s) || e.LastName.Contains(s) || e.EmployeeCode.Contains(s));
        }

        var rows = await employees
            .Select(e => new
            {
                e.Id,
                Name = (e.FirstName + " " + e.LastName).Trim(),
                e.EmployeeCode,
                Department = e.Department!.Name,
                Designation = e.Designation!.Name,
                WeeklyOff = db.Shifts.Where(s => s.Id == e.ShiftId).Select(s => s.WeeklyOffDays).FirstOrDefault(),
                Record = db.AttendanceRecords.FirstOrDefault(r => r.EmployeeId == e.Id && r.AttendanceDate == day),
                LastEvent = db.AttendanceEvents.Where(x => x.EmployeeId == e.Id && x.AttendanceDate == day).OrderByDescending(x => x.OccurredAtUtc)
                    .Select(x => new { x.GeofenceStatus, x.DistanceMeters }).FirstOrDefault(),
                Field = db.FieldAssignments.Where(a => a.AssigneeEmployeeId == e.Id && a.ExpectedDate == day
                        && a.Status != FieldAssignmentStatus.Cancelled && a.Status != FieldAssignmentStatus.Declined)
                    .OrderBy(a => a.ExpectedStartTime).Select(a => a.DestinationName + " (" + a.Status.ToString() + ")").FirstOrDefault(),
            })
            .OrderBy(x => x.Name)
            .Take(1000)
            .ToListAsync(cancellationToken);

        var result = rows.Select(x =>
        {
            var r = x.Record;
            var status = r?.Status.ToString()
                ?? (Domain.Scheduling.WeekDaysExtensions.Contains(x.WeeklyOff, day.DayOfWeek) ? nameof(AttendanceStatus.WeeklyOff)
                    : isToday ? "NotCheckedIn" : nameof(AttendanceStatus.Absent));
            return new LiveActivityRow(x.Id, x.Name, x.EmployeeCode, x.Department, x.Designation, status, r?.FirstCheckInUtc, r?.LastCheckOutUtc,
                r?.LastEventUtc, r?.OpenSessionStartUtc != null, r?.PrimaryMethod, x.LastEvent?.GeofenceStatus, x.LastEvent?.DistanceMeters,
                r?.HasRiskFlags ?? false, x.Field, r?.WorkedMinutes ?? 0, r?.LateMinutes ?? 0);
        });

        if (!string.IsNullOrWhiteSpace(filter.Status))
        {
            result = result.Where(r => string.Equals(r.Status, filter.Status, StringComparison.OrdinalIgnoreCase));
        }

        if (filter.Method is { } method)
        {
            result = result.Where(r => r.Method == method);
        }

        return result.OrderByDescending(r => r.LastActivityUtc ?? DateTime.MinValue).ThenBy(r => r.EmployeeName).ToList();
    }

    private async Task<(IQueryable<Employee> Employees, string Label)?> ScopedEmployeesAsync(CancellationToken cancellationToken)
    {
        var scope = await dataScope.GetAttendanceScopeAsync(cancellationToken);
        if (scope.Level is DataScopeLevel.None or DataScopeLevel.Self)
        {
            return null;
        }

        var label = scope.Level switch
        {
            DataScopeLevel.Organization => "Organization",
            DataScopeLevel.Department => "My department",
            _ => "My team",
        };
        return (dataScope.Apply(db.Employees.AsNoTracking(), scope), label);
    }

    private DateOnly Today() => IndiaTime.DateOf(clock.GetUtcNow().UtcDateTime);
}

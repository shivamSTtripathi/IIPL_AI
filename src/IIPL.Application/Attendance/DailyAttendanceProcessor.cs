using IIPL.Application.Abstractions;
using IIPL.Domain.Attendance;
using IIPL.Domain.Field;
using IIPL.Domain.Organization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace IIPL.Application.Attendance;

public interface IDailyAttendanceProcessor
{
    /// <summary>
    /// Finalises a past day: open sessions become Incomplete (no check-out time is invented), working days
    /// without attendance become Absent, weekly offs become Weekly Off, and unstarted field assignments become Missed.
    /// Safe to run more than once.
    /// </summary>
    Task<int> CloseDayAsync(DateOnly date, CancellationToken cancellationToken = default);
}

public sealed class DailyAttendanceProcessor(IApplicationDbContext db, ILogger<DailyAttendanceProcessor> logger) : IDailyAttendanceProcessor
{
    public async Task<int> CloseDayAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.DateOfJoining <= date
                && (e.Status == EmploymentStatus.Active || e.Status == EmploymentStatus.Probation || e.Status == EmploymentStatus.Notice))
            .Select(e => new { e.Id, e.ShiftId })
            .ToListAsync(cancellationToken);

        var shifts = await db.Shifts.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        var records = await db.AttendanceRecords.Where(r => r.AttendanceDate == date).ToDictionaryAsync(r => r.EmployeeId, cancellationToken);
        var events = (await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.AttendanceDate == date)
                .Select(e => new { e.EmployeeId, Snapshot = new AttendanceEventSnapshot(e.EventType, e.Method, e.OccurredAtUtc, e.RiskFlags) })
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.EmployeeId, x => x.Snapshot);

        var changed = 0;
        foreach (var employee in employees)
        {
            if (!shifts.TryGetValue(employee.ShiftId, out var shift))
            {
                continue;
            }

            records.TryGetValue(employee.Id, out var record);
            if (record is { IsClosed: true })
            {
                continue;
            }

            if (record is null)
            {
                record = new AttendanceRecord(employee.Id, date);
                db.AttendanceRecords.Add(record);
            }

            record.Apply(AttendanceCalculator.Calculate(ShiftRule.From(shift), date, events[employee.Id].ToList(), shift.IsWeeklyOff(date), dayClosed: true));
            changed++;
        }

        var missed = await db.FieldAssignments
            .Where(a => a.ExpectedDate == date && (a.Status == FieldAssignmentStatus.Assigned || a.Status == FieldAssignmentStatus.Accepted))
            .ToListAsync(cancellationToken);
        missed.ForEach(a => a.MarkMissed());

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Closed attendance day {Date}: {Records} records finalised, {Missed} field assignments missed", date, changed, missed.Count);
        return changed;
    }
}

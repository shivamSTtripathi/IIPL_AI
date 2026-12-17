using IIPL.Application.Abstractions;
using IIPL.Domain.Attendance;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Attendance;

/// <summary>Keeps the daily <see cref="AttendanceRecord"/> in step with the immutable event log.</summary>
internal static class AttendanceRecorder
{
    /// <summary>Recomputes the daily record from all saved events of the day plus <paramref name="newEvent"/> (not yet saved).</summary>
    public static async Task<AttendanceRecord> RecalculateAsync(IApplicationDbContext db, int employeeId, DateOnly date, ShiftRule rule, bool isWeeklyOff,
        AttendanceEvent newEvent, CancellationToken cancellationToken)
    {
        var events = await db.AttendanceEvents.AsNoTracking()
            .Where(e => e.EmployeeId == employeeId && e.AttendanceDate == date)
            .Select(e => new AttendanceEventSnapshot(e.EventType, e.Method, e.OccurredAtUtc, e.RiskFlags))
            .ToListAsync(cancellationToken);
        events.Add(new AttendanceEventSnapshot(newEvent.EventType, newEvent.Method, newEvent.OccurredAtUtc, newEvent.RiskFlags));

        var record = await db.AttendanceRecords.FirstOrDefaultAsync(r => r.EmployeeId == employeeId && r.AttendanceDate == date, cancellationToken);
        if (record is null)
        {
            record = new AttendanceRecord(employeeId, date);
            db.AttendanceRecords.Add(record);
        }

        record.Apply(AttendanceCalculator.Calculate(rule, date, events, isWeeklyOff, dayClosed: false));
        return record;
    }

    /// <summary>
    /// Midnight reset (IST): a session still open from an earlier day is closed here, so a forgotten punch-out never
    /// carries into the next day. The day is finalised the same way as the end-of-day job does it: the open session gets
    /// no invented punch-out time, so only the completed in-to-out sessions count as worked time and the day is marked
    /// Incomplete for HR or the manager to correct. Changes are tracked, not saved. Returns true when a session was closed.
    /// </summary>
    public static async Task<bool> CloseStaleSessionAsync(IApplicationDbContext db, int employeeId, DateOnly today, CancellationToken cancellationToken)
    {
        var stale = await db.AttendanceRecords
            .Where(r => r.EmployeeId == employeeId && r.OpenSessionStartUtc != null && !r.IsClosed && r.AttendanceDate < today)
            .ToListAsync(cancellationToken);
        if (stale.Count == 0)
        {
            return false;
        }

        var shift = await db.Employees.AsNoTracking()
            .Where(e => e.Id == employeeId)
            .Join(db.Shifts.AsNoTracking(), e => e.ShiftId, s => s.Id, (_, s) => s)
            .FirstAsync(cancellationToken);

        foreach (var record in stale)
        {
            var date = record.AttendanceDate;
            var events = await db.AttendanceEvents.AsNoTracking()
                .Where(e => e.EmployeeId == employeeId && e.AttendanceDate == date)
                .Select(e => new AttendanceEventSnapshot(e.EventType, e.Method, e.OccurredAtUtc, e.RiskFlags))
                .ToListAsync(cancellationToken);
            record.Apply(AttendanceCalculator.Calculate(ShiftRule.From(shift), date, events, shift.IsWeeklyOff(date), dayClosed: true));
        }

        return true;
    }

    public static Task<AttendanceRecord?> FindOpenSessionAsync(IApplicationDbContext db, int employeeId, CancellationToken cancellationToken) =>
        db.AttendanceRecords
            .Where(r => r.EmployeeId == employeeId && r.OpenSessionStartUtc != null && !r.IsClosed)
            .OrderByDescending(r => r.AttendanceDate)
            .FirstOrDefaultAsync(cancellationToken);
}

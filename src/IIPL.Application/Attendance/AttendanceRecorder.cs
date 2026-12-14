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

    public static Task<AttendanceRecord?> FindOpenSessionAsync(IApplicationDbContext db, int employeeId, CancellationToken cancellationToken) =>
        db.AttendanceRecords
            .Where(r => r.EmployeeId == employeeId && r.OpenSessionStartUtc != null && !r.IsClosed)
            .OrderByDescending(r => r.AttendanceDate)
            .FirstOrDefaultAsync(cancellationToken);
}

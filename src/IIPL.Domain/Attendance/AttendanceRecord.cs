using IIPL.Domain.Common;

namespace IIPL.Domain.Attendance;

/// <summary>
/// Daily attendance summary for one employee, derived from that day's <see cref="AttendanceEvent"/>s.
/// It can always be recomputed from the events.
/// </summary>
public sealed class AttendanceRecord : Entity<long>, IAuditable
{
    private AttendanceRecord() { }

    public AttendanceRecord(int employeeId, DateOnly attendanceDate)
    {
        EmployeeId = employeeId;
        AttendanceDate = attendanceDate;
    }

    public int EmployeeId { get; private set; }
    public DateOnly AttendanceDate { get; private set; }
    public DateTime? FirstCheckInUtc { get; private set; }
    public DateTime? LastCheckOutUtc { get; private set; }

    /// <summary>Start of the currently open session; null when the employee is not checked in.</summary>
    public DateTime? OpenSessionStartUtc { get; private set; }
    public int WorkedMinutes { get; private set; }
    public int BreakMinutes { get; private set; }
    public int LateMinutes { get; private set; }
    public int EarlyLeaveMinutes { get; private set; }
    public int OvertimeMinutes { get; private set; }
    public AttendanceStatus Status { get; private set; }
    public AttendanceMethod? PrimaryMethod { get; private set; }
    public bool HasRiskFlags { get; private set; }
    public bool IsClosed { get; private set; }
    public DateTime? LastEventUtc { get; private set; }

    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public bool IsCheckedIn => OpenSessionStartUtc.HasValue;

    public void Apply(AttendanceSummary summary)
    {
        FirstCheckInUtc = summary.FirstCheckInUtc;
        LastCheckOutUtc = summary.LastCheckOutUtc;
        OpenSessionStartUtc = summary.OpenSessionStartUtc;
        WorkedMinutes = summary.WorkedMinutes;
        BreakMinutes = summary.BreakMinutes;
        LateMinutes = summary.LateMinutes;
        EarlyLeaveMinutes = summary.EarlyLeaveMinutes;
        OvertimeMinutes = summary.OvertimeMinutes;
        Status = summary.Status;
        PrimaryMethod = summary.PrimaryMethod;
        HasRiskFlags = summary.HasRiskFlags;
        IsClosed = summary.IsClosed;
        LastEventUtc = summary.LastEventUtc;
    }
}

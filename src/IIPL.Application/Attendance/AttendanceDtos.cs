using IIPL.Domain.Attendance;

namespace IIPL.Application.Attendance;

/// <summary>Position and device data sent by the browser. The server never trusts ClientTimeUtc.</summary>
public sealed record CheckInRequest(
    decimal? Latitude,
    decimal? Longitude,
    decimal? AccuracyMeters,
    DateTime? ClientTimeUtc,
    string? DeviceRef,
    string? IdempotencyKey,
    AttendanceMethod Method = AttendanceMethod.OfficeGps);

public sealed record CheckOutRequest(
    decimal? Latitude,
    decimal? Longitude,
    decimal? AccuracyMeters,
    DateTime? ClientTimeUtc,
    string? DeviceRef,
    string? IdempotencyKey);

public sealed record AttendanceActionResult(
    long EventId,
    string Action,
    DateTime OccurredAtUtc,
    string OccurredAtIst,
    GeofenceStatus GeofenceStatus,
    decimal? DistanceMeters,
    VerificationStatus VerificationStatus,
    RiskFlags RiskFlags,
    AttendanceStatus DayStatus,
    string Message,
    bool Replayed);

public sealed record AttendanceEventDto(
    long Id,
    AttendanceEventType EventType,
    AttendanceMethod Method,
    DateTime OccurredAtUtc,
    GeofenceStatus GeofenceStatus,
    decimal? DistanceMeters,
    decimal? AccuracyMeters,
    VerificationStatus VerificationStatus,
    RiskFlags RiskFlags,
    decimal? Latitude,
    decimal? Longitude);

public sealed record TodayAttendanceDto(
    DateOnly Date,
    AttendanceStatus? Status,
    bool IsCheckedIn,
    DateTime? FirstCheckInUtc,
    DateTime? LastCheckOutUtc,
    DateTime? OpenSessionStartUtc,
    int CompletedWorkedMinutes,
    int LateMinutes,
    string ShiftName,
    TimeOnly ShiftStart,
    TimeOnly ShiftEnd,
    bool IsWeeklyOff,
    OfficeInfoDto? Office,
    bool ConsentRequired,
    string ConsentNoticeVersion,
    IReadOnlyList<AttendanceEventDto> Events,
    int TotalInOutMinutes = 0);

public sealed record OfficeInfoDto(int Id, string Name, decimal Latitude, decimal Longitude, int RadiusMeters, int MaxAccuracyMeters);

public sealed record AttendanceDayDto(
    DateOnly Date,
    AttendanceStatus Status,
    DateTime? FirstCheckInUtc,
    DateTime? LastCheckOutUtc,
    int WorkedMinutes,
    int BreakMinutes,
    int LateMinutes,
    int EarlyLeaveMinutes,
    int OvertimeMinutes,
    AttendanceMethod? Method,
    bool HasRiskFlags,
    bool IsCheckedIn);

public sealed record MonthSummaryDto(
    int Year,
    int Month,
    int Present,
    int Late,
    int HalfDay,
    int Absent,
    int FieldDuty,
    int Incomplete,
    int WeeklyOff,
    int TotalWorkedMinutes,
    IReadOnlyList<CalendarDayDto> Days);

/// <summary>A calendar cell. Status is null for future days and for today before check-in.</summary>
public sealed record CalendarDayDto(DateOnly Date, AttendanceStatus? Status, int WorkedMinutes, bool IsWeeklyOff, bool IsFuture);

public sealed record EmployeeAttendanceDto(int EmployeeId, string EmployeeName, string EmployeeCode, bool LocationsVisible,
    IReadOnlyList<AttendanceDayDto> Days, IReadOnlyList<AttendanceEventDto> Events);

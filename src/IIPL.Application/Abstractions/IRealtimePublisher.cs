namespace IIPL.Application.Abstractions;

/// <summary>Live update sent to dashboards after an attendance change.</summary>
public sealed record AttendanceChangedMessage(
    int EmployeeId,
    string EmployeeName,
    string EmployeeCode,
    int DepartmentId,
    int? ManagerId,
    string Action,
    string Status,
    DateTime OccurredAtUtc);

public interface IRealtimePublisher
{
    Task PublishAttendanceChangedAsync(AttendanceChangedMessage message, CancellationToken cancellationToken = default);
}

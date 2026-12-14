using System.Globalization;
using IIPL.Application.Abstractions;
using IIPL.Application.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace IIPL.Web.Hubs;

/// <summary>
/// Real-time attendance updates. On connect, each user joins only the groups their data scope allows:
/// "org" (organization), "dept:{id}" (department), "team:{managerEmployeeId}" (direct reports) and "emp:{id}" (self).
/// </summary>
[Authorize]
public sealed class AttendanceHub(IDataScopeService dataScope, IPermissionService permissions, ICurrentUser currentUser) : Hub
{
    public const string Path = "/hubs/attendance";

    public override async Task OnConnectedAsync()
    {
        if (currentUser.EmployeeId is { } me)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, EmployeeGroup(me));
        }

        if (currentUser.UserId is { } userId && await permissions.HasPermissionAsync(userId, Permissions.Dashboard.ViewManagement))
        {
            var scope = await dataScope.GetAttendanceScopeAsync();
            var group = scope.Level switch
            {
                DataScopeLevel.Organization => OrganizationGroup,
                DataScopeLevel.Department when scope.DepartmentId.HasValue => DepartmentGroup(scope.DepartmentId.Value),
                DataScopeLevel.Team when scope.EmployeeId.HasValue => TeamGroup(scope.EmployeeId.Value),
                _ => null,
            };
            if (group is not null)
            {
                await Groups.AddToGroupAsync(Context.ConnectionId, group);
            }
        }

        await base.OnConnectedAsync();
    }

    public const string OrganizationGroup = "org";
    public static string DepartmentGroup(int id) => "dept:" + id.ToString(CultureInfo.InvariantCulture);
    public static string TeamGroup(int managerEmployeeId) => "team:" + managerEmployeeId.ToString(CultureInfo.InvariantCulture);
    public static string EmployeeGroup(int id) => "emp:" + id.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Publishes attendance changes to the hub groups that may see them.</summary>
public sealed class SignalRRealtimePublisher(IHubContext<AttendanceHub> hub) : IRealtimePublisher
{
    public Task PublishAttendanceChangedAsync(AttendanceChangedMessage message, CancellationToken cancellationToken = default)
    {
        var groups = new List<string>
        {
            AttendanceHub.OrganizationGroup,
            AttendanceHub.DepartmentGroup(message.DepartmentId),
            AttendanceHub.EmployeeGroup(message.EmployeeId),
        };
        if (message.ManagerId is { } managerId)
        {
            groups.Add(AttendanceHub.TeamGroup(managerId));
        }

        return hub.Clients.Groups(groups).SendAsync("attendanceChanged", new
        {
            message.EmployeeId,
            message.EmployeeName,
            message.EmployeeCode,
            message.Action,
            message.Status,
            message.OccurredAtUtc,
        }, cancellationToken);
    }
}

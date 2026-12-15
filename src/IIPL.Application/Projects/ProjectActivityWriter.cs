using System.Text.Json;
using System.Text.Json.Serialization;
using IIPL.Application.Abstractions;
using IIPL.Domain.Projects;
using Microsoft.EntityFrameworkCore;

namespace IIPL.Application.Projects;

/// <summary>
/// Adds project timeline entries to the current unit of work, so each entry is saved atomically with the change it describes.
/// Security-relevant changes are additionally written to the audit log by the calling service.
/// </summary>
public sealed class ProjectActivityWriter(IApplicationDbContext db, ICurrentUser currentUser, TimeProvider clock)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new JsonStringEnumConverter() } };
    private string? _actorName;

    public async Task AddAsync(
        int projectId,
        ProjectActivityType type,
        string summary,
        object? oldValues = null,
        object? newValues = null,
        int? moduleId = null,
        int? taskId = null,
        string? comment = null,
        CancellationToken cancellationToken = default)
    {
        if (_actorName is null && currentUser.EmployeeId is { } employeeId)
        {
            _actorName = await db.Employees.AsNoTracking().Where(e => e.Id == employeeId)
                .Select(e => e.FirstName + " " + e.LastName).FirstOrDefaultAsync(cancellationToken);
        }

        _actorName ??= currentUser.UserName ?? "system";
        db.ProjectActivities.Add(new ProjectActivity(clock.GetUtcNow().UtcDateTime, projectId, moduleId, taskId, currentUser.UserId,
            currentUser.EmployeeId, _actorName, type, summary, comment, Serialize(oldValues), Serialize(newValues)));
    }

    private static string? Serialize(object? value) => value is null ? null : JsonSerializer.Serialize(value, JsonOptions);
}

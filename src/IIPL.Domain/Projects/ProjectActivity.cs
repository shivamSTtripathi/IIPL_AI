using IIPL.Domain.Common;

namespace IIPL.Domain.Projects;

/// <summary>Append-only project timeline entry (project, module and task history, comments and blockers).</summary>
public sealed class ProjectActivity : Entity<long>
{
    private ProjectActivity() { }

    public ProjectActivity(DateTime occurredAtUtc, int projectId, int? moduleId, int? taskId, int? actorUserId, int? actorEmployeeId,
        string actorName, ProjectActivityType type, string summary, string? comment, string? oldValues, string? newValues)
    {
        OccurredAtUtc = occurredAtUtc;
        ProjectId = projectId;
        ModuleId = moduleId;
        TaskId = taskId;
        ActorUserId = actorUserId;
        ActorEmployeeId = actorEmployeeId;
        ActorName = Truncate(string.IsNullOrWhiteSpace(actorName) ? "system" : actorName.Trim(), 150);
        Type = type;
        Summary = Truncate(Guard.Required(summary, nameof(Summary), int.MaxValue), 500);
        Comment = Guard.Optional(comment, nameof(Comment), 2000);
        OldValues = oldValues;
        NewValues = newValues;
    }

    public DateTime OccurredAtUtc { get; private set; }
    public int ProjectId { get; private set; }
    public int? ModuleId { get; private set; }
    public int? TaskId { get; private set; }
    public int? ActorUserId { get; private set; }
    public int? ActorEmployeeId { get; private set; }
    public string ActorName { get; private set; } = string.Empty;
    public ProjectActivityType Type { get; private set; }
    public string Summary { get; private set; } = string.Empty;
    public string? Comment { get; private set; }
    public string? OldValues { get; private set; }
    public string? NewValues { get; private set; }

    private static string Truncate(string value, int max) => value.Length > max ? value[..max] : value;
}

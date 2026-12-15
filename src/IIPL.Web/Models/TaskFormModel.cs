using IIPL.Application.Projects;
using IIPL.Domain.Projects;

namespace IIPL.Web.Models;

/// <summary>Mutable form model for the task create/edit screen.</summary>
public sealed class TaskFormModel
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public int ModuleId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public ProjectPriority Priority { get; set; } = ProjectPriority.Medium;
    public DateOnly? StartDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public decimal? EstimatedHours { get; set; }
    public string? Remarks { get; set; }
    public ProjectTaskStatus InitialStatus { get; set; } = ProjectTaskStatus.ToDo;
    public int? AssigneeEmployeeId { get; set; }
    public string? RowVersion { get; set; }

    public bool IsNew => Id == 0;

    public TaskInput ToInput() => new(ProjectId, ModuleId, Title ?? string.Empty, Description, Priority, StartDate, DueDate, EstimatedHours, Remarks,
        InitialStatus, AssigneeEmployeeId);

    public byte[]? RowVersionBytes() => string.IsNullOrEmpty(RowVersion) ? null : Convert.FromBase64String(RowVersion);

    public static TaskFormModel From(TaskDetailDto t) => new()
    {
        Id = t.Id,
        ProjectId = t.ProjectId,
        ModuleId = t.ModuleId,
        Title = t.Title,
        Description = t.Description,
        Priority = t.Priority,
        StartDate = t.StartDate,
        DueDate = t.DueDate,
        EstimatedHours = t.EstimatedHours,
        Remarks = t.Remarks,
        RowVersion = Convert.ToBase64String(t.RowVersion),
    };
}

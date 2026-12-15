using IIPL.Application.Projects;
using IIPL.Domain.Projects;

namespace IIPL.Web.Models;

/// <summary>Mutable form model for the project create/edit screen.</summary>
public sealed class ProjectFormModel
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Objectives { get; set; }
    public int? DepartmentId { get; set; }
    public int? ProjectManagerEmployeeId { get; set; }
    public ProjectPriority Priority { get; set; } = ProjectPriority.Medium;
    public ProjectStatus Status { get; set; } = ProjectStatus.Planning;
    public DateOnly? StartDate { get; set; }
    public DateOnly? ExpectedEndDate { get; set; }
    public string? RowVersion { get; set; }

    public bool IsNew => Id == 0;

    public ProjectInput ToInput() => new(Code ?? string.Empty, Name ?? string.Empty, Description, Objectives, DepartmentId, ProjectManagerEmployeeId,
        Priority, Status, StartDate, ExpectedEndDate, string.IsNullOrEmpty(RowVersion) ? null : Convert.FromBase64String(RowVersion));

    public static ProjectFormModel From(ProjectDetailDto p) => new()
    {
        Id = p.Id,
        Code = p.Code,
        Name = p.Name,
        Description = p.Description,
        Objectives = p.Objectives,
        DepartmentId = p.DepartmentId,
        ProjectManagerEmployeeId = p.ProjectManagerEmployeeId,
        Priority = p.Priority,
        Status = p.Status,
        StartDate = p.StartDate,
        ExpectedEndDate = p.ExpectedEndDate,
        RowVersion = Convert.ToBase64String(p.RowVersion),
    };
}

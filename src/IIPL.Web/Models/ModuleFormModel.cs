using IIPL.Application.Projects;
using IIPL.Domain.Projects;

namespace IIPL.Web.Models;

/// <summary>Mutable form model for the module create/edit screen.</summary>
public sealed class ModuleFormModel
{
    public int Id { get; set; }
    public int ProjectId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Responsibilities { get; set; }
    public ProjectPriority Priority { get; set; } = ProjectPriority.Medium;
    public DateOnly? StartDate { get; set; }
    public DateOnly? DueDate { get; set; }
    public bool IsCritical { get; set; }
    public int SortOrder { get; set; }
    public string? RowVersion { get; set; }

    public bool IsNew => Id == 0;

    public ModuleInput ToInput() => new(Name ?? string.Empty, Description, Responsibilities, Priority, StartDate, DueDate, IsCritical, SortOrder);

    public byte[]? RowVersionBytes() => string.IsNullOrEmpty(RowVersion) ? null : Convert.FromBase64String(RowVersion);

    public static ModuleFormModel From(ModuleDetailDto m) => new()
    {
        Id = m.Id,
        ProjectId = m.ProjectId,
        Name = m.Name,
        Description = m.Description,
        Responsibilities = m.Responsibilities,
        Priority = m.Priority,
        StartDate = m.StartDate,
        DueDate = m.DueDate,
        IsCritical = m.IsCritical,
        SortOrder = m.SortOrder,
        RowVersion = Convert.ToBase64String(m.RowVersion),
    };
}

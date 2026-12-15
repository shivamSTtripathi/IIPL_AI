using IIPL.Domain.Common;

namespace IIPL.Domain.Projects;

/// <summary>
/// A self-reported daily work entry. Kept completely separate from attendance: it is never derived from
/// check-in/out times and attendance is never derived from it. The daily total per employee is capped at 24 hours by the service.
/// </summary>
public sealed class EmployeeWorkUpdate : AuditableEntity
{
    public const decimal MaxHoursPerDay = 24m;

    private EmployeeWorkUpdate() { }

    public EmployeeWorkUpdate(int employeeId, DateOnly workDate, int projectId, int? moduleId, int? taskId, decimal hoursSpent,
        string summary, string? blockers, byte? progressAfter)
    {
        if (hoursSpent <= 0 || hoursSpent > MaxHoursPerDay)
        {
            throw new DomainException("Hours spent must be more than 0 and at most 24.");
        }

        if (progressAfter is > 100)
        {
            throw new DomainException("Progress must be between 0 and 100.");
        }

        EmployeeId = employeeId;
        WorkDate = workDate;
        ProjectId = projectId;
        ModuleId = moduleId;
        TaskId = taskId;
        HoursSpent = hoursSpent;
        Summary = Guard.Required(summary, nameof(Summary), 2000);
        Blockers = Guard.Optional(blockers, nameof(Blockers), 1000);
        ProgressAfter = progressAfter;
    }

    public int EmployeeId { get; private set; }
    public DateOnly WorkDate { get; private set; }
    public int ProjectId { get; private set; }
    public int? ModuleId { get; private set; }
    public int? TaskId { get; private set; }
    public decimal HoursSpent { get; private set; }
    public string Summary { get; private set; } = string.Empty;
    public string? Blockers { get; private set; }
    public byte? ProgressAfter { get; private set; }
}

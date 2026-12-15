namespace IIPL.Application.ProjectReports;

public enum ProjectReportKind
{
    ProjectEmployees = 1,
    EmployeeProjects = 2,
    ModuleProgress = 3,
    TaskCompletion = 4,
    DelayedTasks = 5,
    EmployeeWorkload = 6,
    ProjectDependencies = 7,
    EmployeeContribution = 8,
    ProjectCompletion = 9,
}

/// <summary>Who may run a report: project reports need Projects.ViewReports; employee reports need employee-work monitoring rights.</summary>
public enum ReportAudience
{
    Projects = 1,
    Employees = 2,
}

[Flags]
public enum ReportFilters
{
    None = 0,
    Project = 1,
    Department = 2,
    Employee = 4,
    DateRange = 8,
}

/// <summary>A report the page lists. <see cref="DepartmentMeaning"/> and <see cref="DateMeaning"/> say what those filters apply to.</summary>
public sealed record ProjectReportDefinition(
    ProjectReportKind Kind, string Slug, string Title, string Description, ReportAudience Audience, ReportFilters Filters, string? DepartmentMeaning,
    string? DateMeaning, int DefaultDays = 0)
{
    public bool Supports(ReportFilters filter) => (Filters & filter) == filter;
}

public sealed record ProjectReportFilter(int? ProjectId = null, int? DepartmentId = null, int? EmployeeId = null, DateOnly? From = null, DateOnly? To = null);

public static class ProjectReportCatalog
{
    private const string ProjectDepartment = "the project's department";
    private const string EmployeeDepartment = "the employee's department";

    public static IReadOnlyList<ProjectReportDefinition> All { get; } =
    [
        new(ProjectReportKind.ProjectEmployees, "project-employees", "Project-wise employee report",
            "Everyone assigned to each project: role, modules, task counts, estimated hours left and recorded work hours.",
            ReportAudience.Projects, ReportFilters.Project | ReportFilters.Department | ReportFilters.Employee | ReportFilters.DateRange,
            EmployeeDepartment, "recorded work hours"),
        new(ProjectReportKind.EmployeeProjects, "employee-projects", "Employee-wise project report",
            "Each employee's current and past projects with role, modules, task counts and project progress.",
            ReportAudience.Employees, ReportFilters.Project | ReportFilters.Department | ReportFilters.Employee | ReportFilters.DateRange,
            EmployeeDepartment, "recorded work hours"),
        new(ProjectReportKind.ModuleProgress, "module-progress", "Module-wise progress report",
            "Every module with its status, lead, team size, task counts and weighted progress.",
            ReportAudience.Projects, ReportFilters.Project | ReportFilters.Department, ProjectDepartment, null),
        new(ProjectReportKind.TaskCompletion, "task-completion", "Task completion report",
            "Tasks completed in the period, with assignees and whether they were finished by their due date.",
            ReportAudience.Projects, ReportFilters.Project | ReportFilters.Department | ReportFilters.Employee | ReportFilters.DateRange,
            ProjectDepartment, "completion date", DefaultDays: 30),
        new(ProjectReportKind.DelayedTasks, "delayed-tasks", "Delayed task report",
            "Open tasks past their due date, and tasks completed after their due date.",
            ReportAudience.Projects, ReportFilters.Project | ReportFilters.Department | ReportFilters.Employee | ReportFilters.DateRange,
            ProjectDepartment, "completion date of late-completed tasks (overdue open tasks are always listed)"),
        new(ProjectReportKind.EmployeeWorkload, "employee-workload", "Employee workload report",
            "Current project load per employee against the workload limits, with flags.",
            ReportAudience.Employees, ReportFilters.Department | ReportFilters.Employee, EmployeeDepartment, null),
        new(ProjectReportKind.ProjectDependencies, "project-dependencies", "Project dependency report",
            "Module and task dependencies with their status, whether they block work now, and who owns the prerequisite.",
            ReportAudience.Projects, ReportFilters.Project | ReportFilters.Department, ProjectDepartment, null),
        new(ProjectReportKind.EmployeeContribution, "employee-contribution", "Employee contribution report",
            "Work updates, self-reported hours and completed tasks per employee and project in the period.",
            ReportAudience.Employees, ReportFilters.Project | ReportFilters.Department | ReportFilters.Employee | ReportFilters.DateRange,
            EmployeeDepartment, "work date / completion date", DefaultDays: 30),
        new(ProjectReportKind.ProjectCompletion, "project-completion", "Project completion report",
            "Each project's progress, completed modules and tasks, and whether it is or was finished on time.",
            ReportAudience.Projects, ReportFilters.Project | ReportFilters.Department, ProjectDepartment, null),
    ];

    public static ProjectReportDefinition? Find(string? slug) =>
        All.FirstOrDefault(d => string.Equals(d.Slug, slug, StringComparison.OrdinalIgnoreCase));

    public static ProjectReportDefinition Get(ProjectReportKind kind) => All.First(d => d.Kind == kind);
}

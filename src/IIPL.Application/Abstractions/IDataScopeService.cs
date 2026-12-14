using IIPL.Domain.Organization;

namespace IIPL.Application.Abstractions;

public enum DataScopeLevel
{
    None = 0,
    Self = 1,
    Team = 2,
    Department = 3,
    Organization = 4,
}

/// <summary>The range of employee records the current user may see.</summary>
public sealed record DataScope(DataScopeLevel Level, int? EmployeeId, int? DepartmentId)
{
    public static DataScope None { get; } = new(DataScopeLevel.None, null, null);
}

public interface IDataScopeService
{
    /// <summary>Scope for viewing other employees' attendance, derived from the caller's permissions.</summary>
    Task<DataScope> GetAttendanceScopeAsync(CancellationToken cancellationToken = default);

    /// <summary>Restricts an employee query to the given scope.</summary>
    IQueryable<Employee> Apply(IQueryable<Employee> employees, DataScope scope);

    Task<bool> CanAccessEmployeeAsync(int employeeId, CancellationToken cancellationToken = default);
}

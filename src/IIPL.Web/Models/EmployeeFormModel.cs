using IIPL.Application.Employees;
using IIPL.Domain.Organization;

namespace IIPL.Web.Models;

/// <summary>Mutable form model for the employee create/edit screen (records do not round-trip well through HTML forms).</summary>
public sealed class EmployeeFormModel
{
    public int Id { get; set; }
    public string? EmployeeCode { get; set; }
    public string FirstName { get; set; } = string.Empty;
    public string? LastName { get; set; }
    public string Email { get; set; } = string.Empty;
    public string? UserName { get; set; }
    public string? Mobile { get; set; }
    public DateOnly DateOfJoining { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public EmploymentType EmploymentType { get; set; } = EmploymentType.FullTime;
    public int DepartmentId { get; set; }
    public int DesignationId { get; set; }
    public int? BranchId { get; set; }
    public int? ManagerId { get; set; }
    public int ShiftId { get; set; }
    public int AttendancePolicyId { get; set; }
    public int? OfficeLocationId { get; set; }
    public string? RowVersion { get; set; }
    public string? InitialPassword { get; set; }
    public List<string> Roles { get; set; } = [];

    public bool IsNew => Id == 0;

    public EmployeeInput ToInput() => new(FirstName ?? string.Empty, LastName, Email ?? string.Empty, Mobile, DateOfJoining, EmploymentType, DepartmentId, DesignationId,
        BranchId, ManagerId, ShiftId, AttendancePolicyId, OfficeLocationId, string.IsNullOrEmpty(RowVersion) ? null : Convert.FromBase64String(RowVersion),
        DateOfBirth, UpdateDateOfBirth: true, UserName);

    public static EmployeeFormModel From(EmployeeDetailDto e) => new()
    {
        Id = e.Id,
        EmployeeCode = e.EmployeeCode,
        FirstName = e.FirstName,
        LastName = e.LastName,
        Email = e.Email,
        UserName = e.UserName,
        Mobile = e.Mobile,
        DateOfJoining = e.DateOfJoining,
        DateOfBirth = e.DateOfBirth,
        EmploymentType = e.EmploymentType,
        DepartmentId = e.DepartmentId,
        DesignationId = e.DesignationId,
        BranchId = e.BranchId,
        ManagerId = e.ManagerId,
        ShiftId = e.ShiftId,
        AttendancePolicyId = e.AttendancePolicyId,
        OfficeLocationId = e.OfficeLocationId,
        RowVersion = Convert.ToBase64String(e.RowVersion),
        Roles = [.. e.Roles],
    };
}

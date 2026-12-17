using IIPL.Domain.Common;

namespace IIPL.Domain.Organization;

/// <summary>Employee master record. Linked one-to-one with a login account (UserId).</summary>
public sealed class Employee : AuditableEntity
{
    private Employee() { }

    public Employee(
        string employeeCode,
        string firstName,
        string lastName,
        string email,
        string? mobile,
        DateOnly dateOfJoining,
        int departmentId,
        int designationId,
        int? branchId,
        EmploymentType employmentType,
        int shiftId,
        int attendancePolicyId,
        int? officeLocationId,
        bool isSampleData = false)
    {
        EmployeeCode = Guard.Required(employeeCode, nameof(EmployeeCode), 20);
        UpdateProfile(firstName, lastName, email, mobile, dateOfJoining, employmentType);
        Assign(departmentId, designationId, branchId, shiftId, attendancePolicyId, officeLocationId);
        Status = EmploymentStatus.Active;
        IsSampleData = isSampleData;
    }

    public string EmployeeCode { get; private set; } = string.Empty;
    public string FirstName { get; private set; } = string.Empty;
    public string LastName { get; private set; } = string.Empty;
    public string FullName => $"{FirstName} {LastName}".Trim();
    public string Email { get; private set; } = string.Empty;
    public string? Mobile { get; private set; }
    public string? EmergencyContact { get; private set; }
    public DateOnly DateOfJoining { get; private set; }

    /// <summary>
    /// Private personal data: only HR/administrators and the employee see the full date. Everyone else only ever sees
    /// the birthday's day and month (birthday calendar).
    /// </summary>
    public DateOnly? DateOfBirth { get; private set; }

    public DateOnly? DateOfExit { get; private set; }
    public EmploymentType EmploymentType { get; private set; }
    public EmploymentStatus Status { get; private set; }

    public int DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public int DesignationId { get; private set; }
    public Designation? Designation { get; private set; }
    public int? BranchId { get; private set; }
    public Branch? Branch { get; private set; }
    public int? ManagerId { get; private set; }
    public Employee? Manager { get; private set; }

    public int ShiftId { get; private set; }
    public int AttendancePolicyId { get; private set; }
    public int? OfficeLocationId { get; private set; }
    public OfficeLocation? OfficeLocation { get; private set; }

    /// <summary>Identity user id of the login account; null until an account is linked.</summary>
    public int? UserId { get; private set; }

    /// <summary>True for development/demo data. Sample data must never be seeded in production.</summary>
    public bool IsSampleData { get; private set; }

    public bool CanMarkAttendance => Status is EmploymentStatus.Active or EmploymentStatus.Probation or EmploymentStatus.Notice;

    public void UpdateProfile(string firstName, string lastName, string email, string? mobile, DateOnly dateOfJoining, EmploymentType employmentType)
    {
        FirstName = Guard.Required(firstName, nameof(FirstName), 60);
        LastName = Guard.Optional(lastName, nameof(LastName), 60) ?? string.Empty;
        Email = Guard.Required(email, nameof(Email), 256).ToLowerInvariant();
        Mobile = Guard.Optional(mobile, nameof(Mobile), 20);
        DateOfJoining = dateOfJoining;
        EmploymentType = employmentType;
    }

    /// <summary>Earliest accepted date of birth.</summary>
    public static readonly DateOnly MinDateOfBirth = new(1940, 1, 1);

    /// <summary>Minimum age on the date of joining.</summary>
    public const int MinAgeAtJoining = 18;

    /// <summary>Sets or clears the date of birth. It must be in the past and the employee at least 18 on the date of joining.</summary>
    public void SetDateOfBirth(DateOnly? dateOfBirth, DateOnly today)
    {
        if (dateOfBirth is { } dob)
        {
            if (dob >= today)
            {
                throw new DomainException("Date of birth must be in the past.");
            }

            if (dob < MinDateOfBirth)
            {
                throw new DomainException("Date of birth must be on or after 01-01-1940.");
            }

            if (dob.AddYears(MinAgeAtJoining) > DateOfJoining)
            {
                throw new DomainException($"The employee must be at least {MinAgeAtJoining} years old on the date of joining.");
            }
        }

        DateOfBirth = dateOfBirth;
    }

    public void Rename(string firstName, string lastName)
    {
        FirstName = Guard.Required(firstName, nameof(FirstName), 60);
        LastName = Guard.Optional(lastName, nameof(LastName), 60) ?? string.Empty;
    }

    public void UpdateContact(string? mobile, string? emergencyContact)
    {
        Mobile = Guard.Optional(mobile, nameof(Mobile), 20);
        EmergencyContact = Guard.Optional(emergencyContact, nameof(EmergencyContact), 150);
    }

    public void Assign(int departmentId, int designationId, int? branchId, int shiftId, int attendancePolicyId, int? officeLocationId)
    {
        DepartmentId = departmentId;
        DesignationId = designationId;
        BranchId = branchId;
        ShiftId = shiftId;
        AttendancePolicyId = attendancePolicyId;
        OfficeLocationId = officeLocationId;
    }

    /// <summary>Sets the reporting manager. Callers must check for cycles (see EmployeeHierarchy).</summary>
    public void SetManager(int? managerId)
    {
        if (managerId.HasValue && managerId.Value == Id && Id != 0)
        {
            throw new DomainException("An employee cannot report to themselves.");
        }

        ManagerId = managerId;
    }

    public void LinkUser(int userId)
    {
        if (UserId.HasValue && UserId.Value != userId)
        {
            throw new DomainException("Employee is already linked to a different login account.");
        }

        UserId = userId;
    }

    public void ChangeStatus(EmploymentStatus status, DateOnly? dateOfExit)
    {
        Status = status;
        DateOfExit = status == EmploymentStatus.Exited ? dateOfExit : null;
    }
}

using IIPL.Domain.Common;

namespace IIPL.Domain.Organization;

public sealed class Department : AuditableEntity
{
    private Department() { }

    public Department(string code, string name, int? branchId, string? description)
    {
        Update(code, name, branchId, description);
        IsActive = true;
    }

    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public int? BranchId { get; private set; }
    public Branch? Branch { get; private set; }
    public int? HeadEmployeeId { get; private set; }
    public bool IsActive { get; private set; }

    public void Update(string code, string name, int? branchId, string? description)
    {
        Code = Guard.Required(code, nameof(Code), 20).ToUpperInvariant();
        Name = Guard.Required(name, nameof(Name), 100);
        BranchId = branchId;
        Description = Guard.Optional(description, nameof(Description), 300);
    }

    public void SetHead(int? employeeId) => HeadEmployeeId = employeeId;

    public void SetActive(bool isActive) => IsActive = isActive;
}

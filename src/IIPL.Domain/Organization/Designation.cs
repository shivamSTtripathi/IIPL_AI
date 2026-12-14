using IIPL.Domain.Common;

namespace IIPL.Domain.Organization;

public sealed class Designation : AuditableEntity
{
    private Designation() { }

    public Designation(string name, string? description)
    {
        Update(name, description);
        IsActive = true;
    }

    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public bool IsActive { get; private set; }

    public void Update(string name, string? description)
    {
        Name = Guard.Required(name, nameof(Name), 100);
        Description = Guard.Optional(description, nameof(Description), 300);
    }

    public void SetActive(bool isActive) => IsActive = isActive;
}

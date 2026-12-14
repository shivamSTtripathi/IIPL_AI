using IIPL.Domain.Common;

namespace IIPL.Domain.Organization;

public sealed class Branch : AuditableEntity
{
    private Branch() { }

    public Branch(string code, string name, string? address)
    {
        Update(code, name, address);
        IsActive = true;
    }

    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string? Address { get; private set; }
    public bool IsActive { get; private set; }

    public void Update(string code, string name, string? address)
    {
        Code = Guard.Required(code, nameof(Code), 20).ToUpperInvariant();
        Name = Guard.Required(name, nameof(Name), 100);
        Address = Guard.Optional(address, nameof(Address), 300);
    }

    public void SetActive(bool isActive) => IsActive = isActive;
}

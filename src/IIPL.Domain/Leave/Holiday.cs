using IIPL.Domain.Common;
using IIPL.Domain.Scheduling;

namespace IIPL.Domain.Leave;

/// <summary>A company holiday. Without scope rows it applies to everyone; with scopes only to those branches/departments.</summary>
public sealed class Holiday : AuditableEntity
{
    private readonly List<HolidayScope> _scopes = [];

    private Holiday() { }

    public Holiday(DateOnly date, string name, string? description, HolidayCategory category, bool isOptional)
    {
        Update(date, name, description, category, isOptional);
    }

    public DateOnly Date { get; private set; }

    /// <summary>Calendar year of <see cref="Date"/>; holiday lists are kept per year.</summary>
    public int Year { get; private set; }

    public string Name { get; private set; } = string.Empty;
    public string? Description { get; private set; }
    public HolidayCategory Category { get; private set; }

    /// <summary>Optional (restricted) holidays are shown on the calendar but are working days for the working-day count.</summary>
    public bool IsOptional { get; private set; }

    public IReadOnlyList<HolidayScope> Scopes => _scopes;

    public bool IsCompanyWide => _scopes.Count == 0;

    public void Update(DateOnly date, string name, string? description, HolidayCategory category, bool isOptional)
    {
        if (date.Year is < 2000 or > 2100)
        {
            throw new DomainException("Holiday date is out of range.");
        }

        if (!Enum.IsDefined(category))
        {
            throw new DomainException("Unknown holiday category.");
        }

        Date = date;
        Year = date.Year;
        Name = Guard.Required(name, nameof(Name), 100);
        Description = Guard.Optional(description, nameof(Description), 300);
        Category = category;
        IsOptional = isOptional;
    }

    /// <summary>Replaces the applicability. Empty = whole company.</summary>
    public void SetScopes(IEnumerable<(int? BranchId, int? DepartmentId)> scopes)
    {
        ArgumentNullException.ThrowIfNull(scopes);
        _scopes.Clear();
        foreach (var (branchId, departmentId) in scopes.Distinct())
        {
            _scopes.Add(new HolidayScope(this, branchId, departmentId));
        }
    }

    /// <summary>True if the holiday applies to an employee of this branch and department.</summary>
    public bool AppliesTo(int? branchId, int departmentId) =>
        _scopes.Count == 0 || _scopes.Any(s => s.Matches(branchId, departmentId));

    /// <summary>The weekday name, always derived from the date (never typed in).</summary>
    public DayOfWeek DayOfWeek => Date.DayOfWeek;

    public bool FallsOn(WeekDays days) => days.Contains(Date.DayOfWeek);
}

public sealed class HolidayScope : Entity<int>
{
    private HolidayScope() { }

    internal HolidayScope(Holiday holiday, int? branchId, int? departmentId)
    {
        if (branchId is null && departmentId is null)
        {
            throw new DomainException("A holiday scope needs a branch or a department.");
        }

        Holiday = holiday;
        BranchId = branchId;
        DepartmentId = departmentId;
    }

    public int HolidayId { get; private set; }
    public Holiday? Holiday { get; private set; }
    public int? BranchId { get; private set; }
    public int? DepartmentId { get; private set; }

    /// <summary>Both given parts must match (branch AND department when both are set).</summary>
    public bool Matches(int? branchId, int departmentId) =>
        (BranchId is null || BranchId == branchId) && (DepartmentId is null || DepartmentId == departmentId);
}

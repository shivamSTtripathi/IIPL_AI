using IIPL.Domain.Organization;

namespace IIPL.UnitTests.Organization;

public sealed class EmployeeHierarchyTests
{
    // 1 is the MD; 2 reports to 1; 3 reports to 2.
    private static readonly Dictionary<int, int?> Managers = new() { [1] = null, [2] = 1, [3] = 2 };

    [Fact]
    public void Self_management_is_a_cycle() => Assert.True(EmployeeHierarchy.WouldCreateCycle(2, 2, Managers));

    [Fact]
    public void Reporting_to_own_subordinate_is_a_cycle() => Assert.True(EmployeeHierarchy.WouldCreateCycle(1, 3, Managers));

    [Fact]
    public void Normal_change_is_allowed() => Assert.False(EmployeeHierarchy.WouldCreateCycle(3, 1, Managers));
}

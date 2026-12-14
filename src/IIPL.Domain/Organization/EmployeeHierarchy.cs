namespace IIPL.Domain.Organization;

public static class EmployeeHierarchy
{
    /// <summary>
    /// Returns true if making <paramref name="proposedManagerId"/> the manager of <paramref name="employeeId"/>
    /// would create a reporting cycle. <paramref name="managerOf"/> maps employee id to current manager id.
    /// </summary>
    public static bool WouldCreateCycle(int employeeId, int proposedManagerId, IReadOnlyDictionary<int, int?> managerOf)
    {
        var visited = new HashSet<int>();
        int? current = proposedManagerId;
        while (current.HasValue)
        {
            if (current.Value == employeeId)
            {
                return true;
            }

            if (!visited.Add(current.Value) || !managerOf.TryGetValue(current.Value, out var next))
            {
                return false;
            }

            current = next;
        }

        return false;
    }
}

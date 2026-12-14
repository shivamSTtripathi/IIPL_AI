using IIPL.Shared.Results;

namespace IIPL.Application.Authorization;

public sealed record RoleDto(int Id, string Name, string? Description, bool IsSystem, int UserCount, IReadOnlyList<string> Permissions);

/// <summary>Role and permission administration (FR-022, FR-023).</summary>
public interface IRoleAdminService
{
    Task<IReadOnlyList<RoleDto>> ListAsync(CancellationToken cancellationToken = default);
    Task<Result<int>> CreateAsync(string name, string? description, CancellationToken cancellationToken = default);
    Task<Result> SetPermissionsAsync(int roleId, IReadOnlyCollection<string> permissions, CancellationToken cancellationToken = default);
}

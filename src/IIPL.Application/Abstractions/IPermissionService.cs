namespace IIPL.Application.Abstractions;

public interface IPermissionService
{
    /// <summary>Effective permissions of a user (union over all roles). Cached briefly.</summary>
    Task<IReadOnlySet<string>> GetPermissionsAsync(int userId, CancellationToken cancellationToken = default);

    Task<bool> HasPermissionAsync(int userId, string permission, CancellationToken cancellationToken = default);

    /// <summary>Clears cached permissions so role/permission changes apply on the next request.</summary>
    void InvalidateCache();
}

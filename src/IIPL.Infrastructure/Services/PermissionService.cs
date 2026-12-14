using IIPL.Application.Abstractions;
using IIPL.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace IIPL.Infrastructure.Services;

/// <summary>Holds a version number; bumping it invalidates every cached permission set.</summary>
public sealed class PermissionCacheVersion
{
    private int _version;
    public int Current => Volatile.Read(ref _version);
    public void Bump() => Interlocked.Increment(ref _version);
}

public sealed class PermissionService(AppDbContext db, IMemoryCache cache, PermissionCacheVersion version) : IPermissionService
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(60);

    public async Task<IReadOnlySet<string>> GetPermissionsAsync(int userId, CancellationToken cancellationToken = default)
    {
        var key = $"perm:{version.Current}:{userId}";
        if (cache.TryGetValue(key, out IReadOnlySet<string>? cached) && cached is not null)
        {
            return cached;
        }

        var isActive = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (bool?)u.IsActive).FirstOrDefaultAsync(cancellationToken) ?? false;
        IReadOnlySet<string> permissions = isActive
            ? (await (from ur in db.UserRoles.AsNoTracking()
                      join rp in db.RolePermissions.AsNoTracking() on ur.RoleId equals rp.RoleId
                      join p in db.Permissions.AsNoTracking() on rp.PermissionId equals p.Id
                      where ur.UserId == userId
                      select p.Name).Distinct().ToListAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        cache.Set(key, permissions, CacheDuration);
        return permissions;
    }

    public async Task<bool> HasPermissionAsync(int userId, string permission, CancellationToken cancellationToken = default) =>
        (await GetPermissionsAsync(userId, cancellationToken)).Contains(permission);

    public void InvalidateCache() => version.Bump();
}

using IIPL.Application.Leave;
using IIPL.Infrastructure.Persistence;
using IIPL.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace IIPL.Infrastructure.Leave;

/// <summary>Identity and sequence lookups for the leave module.</summary>
public sealed class LeaveDirectory(AppDbContext db) : ILeaveDirectory
{
    /// <summary>
    /// Runs as a plain command on the context's connection and transaction: SQL Server does not allow NEXT VALUE FOR inside the
    /// sub-query that SqlQueryRaw would wrap around it.
    /// </summary>
    public async Task<long> NextApplicationSequenceAsync(CancellationToken cancellationToken = default)
    {
        var connection = db.Database.GetDbConnection();
        var opened = false;
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(cancellationToken);
            opened = true;
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT NEXT VALUE FOR [{Schemas.Leave}].[{LeaveSequences.ApplicationNumbers}]";
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            var value = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
        }
        finally
        {
            if (opened)
            {
                await db.Database.CloseConnectionAsync();
            }
        }
    }

    public async Task<IReadOnlyList<int>> GetActiveUserIdsWithPermissionAsync(string permission, CancellationToken cancellationToken = default) =>
        await (from u in db.Users.AsNoTracking()
               join ur in db.UserRoles.AsNoTracking() on u.Id equals ur.UserId
               join rp in db.RolePermissions.AsNoTracking() on ur.RoleId equals rp.RoleId
               join p in db.Permissions.AsNoTracking() on rp.PermissionId equals p.Id
               where u.IsActive && p.Name == permission
               select u.Id).Distinct().ToListAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<int, string>> GetUserDisplayNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        var ids = userIds.Distinct().ToList();
        return await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => string.IsNullOrWhiteSpace(u.DisplayName) ? u.UserName ?? "User" : u.DisplayName, cancellationToken);
    }
}

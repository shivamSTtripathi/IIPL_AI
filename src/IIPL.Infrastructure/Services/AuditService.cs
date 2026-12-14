using System.Text.Json;
using IIPL.Application.Abstractions;
using IIPL.Domain.Audit;
using IIPL.Infrastructure.Persistence;

namespace IIPL.Infrastructure.Services;

public sealed class AuditService(AppDbContext db, ICurrentUser currentUser, TimeProvider clock) : IAuditService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly string[] SensitiveNames = ["password", "token", "secret", "hash"];

    public void Add(string action, string? entityType = null, string? entityId = null, object? oldValues = null, object? newValues = null) =>
        db.AuditLogs.Add(Create(action, entityType, entityId, oldValues, newValues, currentUser.UserId, currentUser.UserName));

    public async Task WriteAsync(string action, string? entityType = null, string? entityId = null, object? oldValues = null, object? newValues = null,
        int? userId = null, string? userName = null, CancellationToken cancellationToken = default)
    {
        db.AuditLogs.Add(Create(action, entityType, entityId, oldValues, newValues, userId ?? currentUser.UserId, userName ?? currentUser.UserName));
        await db.SaveChangesAsync(cancellationToken);
    }

    private AuditLog Create(string action, string? entityType, string? entityId, object? oldValues, object? newValues, int? userId, string? userName) =>
        new(clock.GetUtcNow().UtcDateTime, userId, userName, action, entityType, entityId, Serialize(oldValues), Serialize(newValues),
            currentUser.IpAddress, currentUser.UserAgent, currentUser.CorrelationId);

    /// <summary>Serialises values to JSON, masking any property whose name suggests a secret.</summary>
    private static string? Serialize(object? value)
    {
        if (value is null)
        {
            return null;
        }

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(value, JsonOptions));
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return doc.RootElement.GetRawText();
        }

        var masked = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            masked[p.Name] = SensitiveNames.Any(s => p.Name.Contains(s, StringComparison.OrdinalIgnoreCase)) ? "***" : p.Value.Clone();
        }

        return JsonSerializer.Serialize(masked, JsonOptions);
    }
}

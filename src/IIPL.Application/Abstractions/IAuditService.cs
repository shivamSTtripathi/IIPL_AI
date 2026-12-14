namespace IIPL.Application.Abstractions;

public interface IAuditService
{
    /// <summary>Adds an audit entry to the current unit of work (saved with the next SaveChanges).</summary>
    void Add(string action, string? entityType = null, string? entityId = null, object? oldValues = null, object? newValues = null);

    /// <summary>Writes an audit entry immediately (for events not tied to a data change, e.g. login).</summary>
    Task WriteAsync(string action, string? entityType = null, string? entityId = null, object? oldValues = null, object? newValues = null,
        int? userId = null, string? userName = null, CancellationToken cancellationToken = default);
}

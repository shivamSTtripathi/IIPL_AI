namespace IIPL.Domain.Common;

/// <summary>Base type for entities identified by a database-generated key.</summary>
public abstract class Entity<TId>
    where TId : struct
{
    public TId Id { get; protected set; }
}

/// <summary>Columns maintained automatically on every insert/update.</summary>
public interface IAuditable
{
    DateTime CreatedAtUtc { get; set; }
    string? CreatedBy { get; set; }
    DateTime? UpdatedAtUtc { get; set; }
    string? UpdatedBy { get; set; }
}

/// <summary>Entities that are hidden instead of physically deleted.</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAtUtc { get; set; }
    string? DeletedBy { get; set; }
}

/// <summary>Mutable master/configuration data: audit columns, soft delete and optimistic concurrency.</summary>
public abstract class AuditableEntity : Entity<int>, IAuditable, ISoftDeletable
{
    public DateTime CreatedAtUtc { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public string? DeletedBy { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

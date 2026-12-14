using IIPL.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace IIPL.Infrastructure.Persistence.Configurations;

internal static class ConfigurationExtensions
{
    public static void ConfigureAuditable<T>(this EntityTypeBuilder<T> b)
        where T : AuditableEntity
    {
        b.Property(e => e.CreatedBy).HasMaxLength(256);
        b.Property(e => e.UpdatedBy).HasMaxLength(256);
        b.Property(e => e.DeletedBy).HasMaxLength(256);
        b.Property(e => e.CreatedAtUtc).HasDefaultValueSql("SYSUTCDATETIME()");
        b.Property(e => e.RowVersion).IsRowVersion();
    }

    public static PropertyBuilder<decimal> Coordinate(this PropertyBuilder<decimal> p) => p.HasPrecision(9, 6);
    public static PropertyBuilder<decimal?> Coordinate(this PropertyBuilder<decimal?> p) => p.HasPrecision(9, 6);
    public static PropertyBuilder<decimal?> Meters(this PropertyBuilder<decimal?> p) => p.HasPrecision(10, 2);
}

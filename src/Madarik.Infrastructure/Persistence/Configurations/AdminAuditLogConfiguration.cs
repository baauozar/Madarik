using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class AdminAuditLogConfiguration : IEntityTypeConfiguration<AdminAuditLog>
{
    public void Configure(EntityTypeBuilder<AdminAuditLog> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.AdminUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.AdminEmail).IsRequired().HasMaxLength(256);
        builder.Property(x => x.ActionName).IsRequired().HasMaxLength(100);
        builder.Property(x => x.TargetEntity).IsRequired().HasMaxLength(100);
        builder.Property(x => x.TargetId).IsRequired().HasMaxLength(150);
        builder.Property(x => x.Details).IsRequired().HasMaxLength(2000);
        builder.Property(x => x.IpAddress).HasMaxLength(64);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.OccurredAtUtc);
        // Filters of the activity log page: by entity type or by user, newest first
        builder.HasIndex(x => new { x.TargetEntity, x.OccurredAtUtc });
        builder.HasIndex(x => new { x.AdminUserId, x.OccurredAtUtc });
        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

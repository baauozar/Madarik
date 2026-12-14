using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations
{
    public sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
    {
        public void Configure(EntityTypeBuilder<OutboxMessage> builder)
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.Type).IsRequired().HasMaxLength(200);
            builder.Property(x => x.ContentJson).IsRequired();
            builder.Property(x => x.Error).HasMaxLength(2000);
            builder.Property(x => x.Recipient).HasMaxLength(256);

            // Account erasure deletes the account's own mail by exact address.
            builder.HasIndex(x => x.Recipient).HasFilter("[Recipient] IS NOT NULL");

            // The processor's read: pending messages, High first, then oldest first.
            builder.HasIndex(x => new { x.Priority, x.OccurredOnUtc })
                .IsDescending(true, false)
                .HasFilter("[ProcessedOnUtc] IS NULL AND [IsDeadLetter] = 0");
        }
    }
}

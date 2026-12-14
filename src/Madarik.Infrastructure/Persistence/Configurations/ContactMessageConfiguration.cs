using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations
{
    public sealed class ContactMessageConfiguration : IEntityTypeConfiguration<ContactMessage>
    {
        public const string OpenPerOrderIndexName = "UX_ContactMessages_OpenPerOrder";

        public void Configure(EntityTypeBuilder<ContactMessage> builder)
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.FullName).IsRequired().HasMaxLength(120);
            builder.Property(x => x.Phone).IsRequired().HasMaxLength(30);
            builder.Property(x => x.Email).IsRequired().HasMaxLength(150);
            builder.Property(x => x.Subject).IsRequired().HasMaxLength(180);
            builder.Property(x => x.Message).IsRequired().HasMaxLength(4000);
            builder.Property(x => x.SenderUserId).HasMaxLength(450);
            // Database defaults, so rows written before these columns (and raw inserts) read as an open message about "other".
            builder.Property(x => x.Topic).HasDefaultValue(ContactMessageTopic.Other);
            builder.Property(x => x.Status).HasDefaultValue(ContactMessageStatus.New);
            builder.Property(x => x.CreatedBy).HasMaxLength(256);
            builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
            builder.Property(x => x.RowVersion).IsRowVersion();

            builder.HasIndex(x => x.CreatedAtUtc);
            // Admin list filtered by status, newest first.
            builder.HasIndex(x => new { x.Status, x.CreatedAtUtc });
            // "My messages", the 5-per-24-hours count, erasure and export by account.
            builder.HasIndex(x => new { x.SenderUserId, x.CreatedAtUtc });
            // One open (New or Replied) message per order: two posts at once leave one row. Also serves the foreign key.
            builder.HasIndex(x => x.OrderId, OpenPerOrderIndexName)
                .IsUnique()
                .HasFilter($"[{nameof(ContactMessage.OrderId)}] IS NOT NULL AND [{nameof(ContactMessage.Status)}] < {(int)ContactMessageStatus.Closed} AND [{nameof(ContactMessage.IsDeleted)}] = 0");

            builder.HasOne<Order>()
                .WithMany()
                .HasForeignKey(x => x.OrderId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasQueryFilter(x => !x.IsDeleted);
        }
    }

}

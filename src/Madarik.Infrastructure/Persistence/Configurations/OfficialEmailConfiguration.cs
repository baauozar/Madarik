using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

/// <summary>
/// The composer's sent records. The body's encryption is set in AppDbContext with the other
/// personal-data columns; the input limit of the body (5000) lives in the validator.
/// </summary>
public sealed class OfficialEmailConfiguration : IEntityTypeConfiguration<OfficialEmail>
{
    public void Configure(EntityTypeBuilder<OfficialEmail> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.SentByUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.ToEmail).IsRequired().HasMaxLength(OfficialEmail.MaxToEmailLength);
        builder.Property(x => x.Subject).IsRequired().HasMaxLength(OfficialEmail.MaxSubjectLength);
        builder.Property(x => x.Body).IsRequired();
        builder.Property(x => x.Status).HasDefaultValue(OfficialEmailStatus.Queued);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        // Single-use send: a second send with the same token loses here ("already queued").
        builder.HasIndex(x => x.SendNonce).IsUnique();
        // 30 sends per hour per admin (a count).
        builder.HasIndex(x => new { x.SentByUserId, x.CreatedAtUtc });
        // 150 per day for the site, the sent list order and the 365-day purge.
        builder.HasIndex(x => x.CreatedAtUtc);
        // Account erasure and export by exact address.
        builder.HasIndex(x => x.ToEmail);

        // The replies of a thread. An admin's "delete message" is a soft delete, so nothing is ever blocked by this key.
        builder.HasOne<ContactMessage>()
            .WithMany()
            .HasForeignKey(x => x.ContactMessageId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class InstructorProfileChangeRequestConfiguration : IEntityTypeConfiguration<InstructorProfileChangeRequest>
{
    public const string PendingIndexName = "UX_InstructorProfileChangeRequests_Pending";

    public void Configure(EntityTypeBuilder<InstructorProfileChangeRequest> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.FullNameEn).IsRequired().HasMaxLength(InstructorProfileLimits.FullNameMax);
        builder.Property(x => x.FullNameAr).IsRequired().HasMaxLength(InstructorProfileLimits.FullNameMax);
        builder.Property(x => x.TitleEn).IsRequired().HasMaxLength(InstructorProfileLimits.TitleMax);
        builder.Property(x => x.TitleAr).IsRequired().HasMaxLength(InstructorProfileLimits.TitleMax);
        builder.Property(x => x.BioSummaryEn).IsRequired().HasMaxLength(InstructorProfileLimits.BioSummaryMax);
        builder.Property(x => x.BioSummaryAr).IsRequired().HasMaxLength(InstructorProfileLimits.BioSummaryMax);
        builder.Property(x => x.BioFullEn).IsRequired().HasMaxLength(InstructorProfileLimits.BioFullMax);
        builder.Property(x => x.BioFullAr).IsRequired().HasMaxLength(InstructorProfileLimits.BioFullMax);
        builder.Property(x => x.RejectionReason).HasMaxLength(InstructorProfileLimits.RejectionReasonMax);
        builder.Property(x => x.ReviewedByUserId).HasMaxLength(450);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);

        // One pending request per profile: two saves at once end as one row (the second save is refused).
        builder.HasIndex(x => x.InstructorProfileId, PendingIndexName)
            .IsUnique()
            .HasFilter("[Status] = 0 AND [IsDeleted] = 0");
        // Admin queue (oldest pending first), dashboard count, housekeeping cutoff.
        builder.HasIndex(x => new { x.Status, x.SubmittedAtUtc });
        // The FK, and a profile's history.
        builder.HasIndex(x => x.InstructorProfileId);

        builder.HasOne(x => x.InstructorProfile)
            .WithMany()
            .HasForeignKey(x => x.InstructorProfileId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

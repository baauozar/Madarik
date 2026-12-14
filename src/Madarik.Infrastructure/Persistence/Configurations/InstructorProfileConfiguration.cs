using Madarik.Domain.Common;
using Madarik.Domain.Entities;
using Madarik.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class InstructorProfileConfiguration : IEntityTypeConfiguration<InstructorProfile>
{
    public void Configure(EntityTypeBuilder<InstructorProfile> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ApplicationUserId).HasMaxLength(450);
        builder.Property(x => x.AverageRating).HasPrecision(3, 2);
        builder.Property(x => x.FullNameEn).IsRequired().HasMaxLength(InstructorProfileLimits.FullNameMax);
        builder.Property(x => x.FullNameAr).IsRequired().HasMaxLength(InstructorProfileLimits.FullNameMax);
        builder.Property(x => x.TitleEn).IsRequired().HasMaxLength(InstructorProfileLimits.TitleMax);
        builder.Property(x => x.TitleAr).IsRequired().HasMaxLength(InstructorProfileLimits.TitleMax);
        builder.Property(x => x.BioSummaryEn).IsRequired().HasMaxLength(InstructorProfileLimits.BioSummaryMax);
        builder.Property(x => x.BioSummaryAr).IsRequired().HasMaxLength(InstructorProfileLimits.BioSummaryMax);
        builder.Property(x => x.BioFullEn).IsRequired().HasMaxLength(InstructorProfileLimits.BioFullMax);
        builder.Property(x => x.BioFullAr).IsRequired().HasMaxLength(InstructorProfileLimits.BioFullMax);
        builder.Property(x => x.PhotoUrl).HasMaxLength(500);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        // RowVersion also changes with the counters, so the edit form relies on EditVersion (IEditVersioned) instead.
        builder.Ignore(x => x.RowVersion);
        builder.Property(x => x.EditVersion).IsConcurrencyToken();

        // One live instructor profile per account (approving after granting the role by hand used to create a second profile).
        builder.HasIndex(x => x.ApplicationUserId)
            .IsUnique()
            .HasFilter("[ApplicationUserId] IS NOT NULL AND [IsDeleted] = 0");

        // Real FK to AspNetUsers
        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.ApplicationUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

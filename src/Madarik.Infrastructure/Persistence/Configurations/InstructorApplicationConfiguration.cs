using Madarik.Domain.Entities;
using Madarik.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class InstructorApplicationConfiguration : IEntityTypeConfiguration<InstructorApplication>
{
    public void Configure(EntityTypeBuilder<InstructorApplication> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ApplicantUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.FullNameEn).IsRequired().HasMaxLength(120);
        builder.Property(x => x.FullNameAr).IsRequired().HasMaxLength(120);
        builder.Property(x => x.TitleEn).IsRequired().HasMaxLength(150);
        builder.Property(x => x.TitleAr).IsRequired().HasMaxLength(150);
        builder.Property(x => x.BioEn).IsRequired().HasMaxLength(2000);
        builder.Property(x => x.BioAr).IsRequired().HasMaxLength(2000);
        builder.Property(x => x.RejectionReason).HasMaxLength(1000);
        builder.Property(x => x.ReviewedByUserId).HasMaxLength(450);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.ApplicantUserId, x.Status });
        builder.HasIndex(x => new { x.Status, x.CreatedAtUtc });

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.ApplicantUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

using Madarik.Domain.Entities;
using Madarik.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class EnrollmentConfiguration : IEntityTypeConfiguration<Enrollment>
{
    public void Configure(EntityTypeBuilder<Enrollment> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudentUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.StudentDisplayNameEn).IsRequired().HasMaxLength(150);
        builder.Property(x => x.StudentDisplayNameAr).IsRequired().HasMaxLength(150);
        builder.Property(x => x.CertificateVerificationCode).HasMaxLength(32); // nullable: generated only when the course is completed
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        // The IsDeleted filter lets a student buy again after a refund (the old Enrollment is soft deleted)
        builder.HasIndex(x => new { x.StudentUserId, x.CourseId })
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");

        // 2.1 Filtered unique index on CertificateVerificationCode for non-empty values
        builder.HasIndex(x => x.CertificateVerificationCode)
            .HasFilter($"[{nameof(Enrollment.CertificateVerificationCode)}] <> '' AND [{nameof(Enrollment.IsDeleted)}] = 0")
            .IsUnique()
            .HasDatabaseName("UX_Enrollments_CertificateVerificationCode");

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.StudentUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Course)
            .WithMany(c => c.Enrollments)
            .HasForeignKey(x => x.CourseId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => x.EnrolledAtUtc);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

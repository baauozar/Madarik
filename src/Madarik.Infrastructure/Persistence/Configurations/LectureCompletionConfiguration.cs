using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class LectureCompletionConfiguration : IEntityTypeConfiguration<LectureCompletion>
{
    public void Configure(EntityTypeBuilder<LectureCompletion> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.EnrollmentId, x.CourseLectureId }).IsUnique();

        builder.HasOne(x => x.Enrollment)
            .WithMany(e => e.CompletedLectures)
            .HasForeignKey(x => x.EnrollmentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne(x => x.CourseLecture)
            .WithMany()
            .HasForeignKey(x => x.CourseLectureId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}


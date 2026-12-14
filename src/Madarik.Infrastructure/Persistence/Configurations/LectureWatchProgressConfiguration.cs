using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class LectureWatchProgressConfiguration : IEntityTypeConfiguration<LectureWatchProgress>
{
    public void Configure(EntityTypeBuilder<LectureWatchProgress> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.EnrollmentId, x.CourseLectureId }).IsUnique();

        builder.HasOne<Enrollment>()
            .WithMany()
            .HasForeignKey(x => x.EnrollmentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasOne<CourseLecture>()
            .WithMany()
            .HasForeignKey(x => x.CourseLectureId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

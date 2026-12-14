using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class SavedCourseConfiguration : IEntityTypeConfiguration<SavedCourse>
{
    public void Configure(EntityTypeBuilder<SavedCourse> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StudentUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.RowVersion).IsRowVersion();

        // One row per student and course (a second "Save" is a no-op); also the "my saved list, newest first" read.
        builder.HasIndex(x => new { x.StudentUserId, x.CourseId }).IsUnique();
        builder.HasIndex(x => new { x.StudentUserId, x.SavedAtUtc });

        builder.HasOne(x => x.Course)
            .WithMany()
            .HasForeignKey(x => x.CourseId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

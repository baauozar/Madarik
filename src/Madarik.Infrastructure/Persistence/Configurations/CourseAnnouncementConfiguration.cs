using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

/// <summary>The entity had no configuration: nvarchar(max) text and no index for the "latest announcements of the course" query.</summary>
public sealed class CourseAnnouncementConfiguration : IEntityTypeConfiguration<CourseAnnouncement>
{
    public void Configure(EntityTypeBuilder<CourseAnnouncement> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.Title).IsRequired().HasMaxLength(200);
        builder.Property(x => x.Content).IsRequired().HasMaxLength(4000);   // = CreateCourseAnnouncementCommandValidator
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);

        builder.HasOne(x => x.Course)
            .WithMany()
            .HasForeignKey(x => x.CourseId)
            .OnDelete(DeleteBehavior.Cascade);

        // GetClassroomAnnouncementsQuery: WHERE CourseId ORDER BY IsPinned DESC, CreatedAtUtc DESC
        builder.HasIndex(x => new { x.CourseId, x.IsPinned, x.CreatedAtUtc });
    }
}

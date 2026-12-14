using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations
{
    public sealed class CourseLectureConfiguration : IEntityTypeConfiguration<CourseLecture>
    {
        public void Configure(EntityTypeBuilder<CourseLecture> builder)
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.TitleEn).IsRequired().HasMaxLength(180);
            builder.Property(x => x.TitleAr).IsRequired().HasMaxLength(180);
            builder.Property(x => x.DurationFormatted).IsRequired().HasMaxLength(16);
            builder.Property(x => x.VideoUrl).HasMaxLength(500);
            builder.Property(x => x.CreatedBy).HasMaxLength(256);
            builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
            builder.Property(x => x.RowVersion).IsRowVersion();

            builder.HasIndex(x => new { x.CourseSectionId, x.DisplayOrder });

            builder.HasOne(x => x.CourseSection)
                .WithMany(x => x.Lectures)
                .HasForeignKey(x => x.CourseSectionId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasQueryFilter(x => !x.IsDeleted);
        }
    }
}

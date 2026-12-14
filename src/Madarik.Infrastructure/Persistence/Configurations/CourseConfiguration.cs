using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class CourseConfiguration : IEntityTypeConfiguration<Course>
{
    public void Configure(EntityTypeBuilder<Course> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.TitleEn).IsRequired().HasMaxLength(180);
        builder.Property(x => x.TitleAr).IsRequired().HasMaxLength(180);
        builder.Property(x => x.Slug).IsRequired().HasMaxLength(180);
        builder.Property(x => x.SlugAr).IsRequired().HasMaxLength(180);
        builder.Property(x => x.DescriptionEn).IsRequired().HasMaxLength(4000);
        builder.Property(x => x.DescriptionAr).IsRequired().HasMaxLength(4000);
        builder.Property(x => x.SearchText).IsRequired();
        builder.Property(x => x.CapstoneBriefEn).HasMaxLength(Course.CapstoneBriefMaxLength);
        builder.Property(x => x.CapstoneBriefAr).HasMaxLength(Course.CapstoneBriefMaxLength);
        builder.Property(x => x.Price).HasPrecision(18, 2);
        builder.Property(x => x.ThumbnailUrl).IsRequired().HasMaxLength(500);
        builder.Property(x => x.PromoVideoEmbedUrl).IsRequired().HasMaxLength(500);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        // RowVersion also changes with the counters, so the edit form relies on EditVersion (IEditVersioned) instead.
        builder.Ignore(x => x.RowVersion);
        builder.Property(x => x.EditVersion).IsConcurrencyToken();

        builder.HasIndex(x => x.Slug)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0");

        builder.HasIndex(x => x.SlugAr)
            .IsUnique()
            .HasFilter("[IsDeleted] = 0 AND [SlugAr] <> N''");

        builder.HasIndex(x => new { x.CategoryId, x.Status, x.IsPopular });

        builder.HasOne(x => x.Category)
            .WithMany(x => x.Courses)
            .HasForeignKey(x => x.CategoryId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.InstructorProfile)
            .WithMany(x => x.Courses)
            .HasForeignKey(x => x.InstructorProfileId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

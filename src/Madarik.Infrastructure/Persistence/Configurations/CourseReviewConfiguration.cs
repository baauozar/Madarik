using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class CourseReviewConfiguration : IEntityTypeConfiguration<CourseReview>
{
    public void Configure(EntityTypeBuilder<CourseReview> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ReviewerName).IsRequired().HasMaxLength(120);
        builder.Property(x => x.ReviewerAvatarUrl).HasMaxLength(500);
        builder.Property(x => x.Comment).IsRequired().HasMaxLength(2000);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.Property(x => x.ReviewerUserId).HasMaxLength(450);
        builder.HasIndex(x => x.CourseId);
        // One review per student: two quick submissions do not create two rows (CreateCourseReviewCommandHandler writes again when it is rejected).
        builder.HasIndex(x => new { x.CourseId, x.ReviewerUserId })
            .IsUnique()
            .HasFilter("[ReviewerUserId] IS NOT NULL AND [IsDeleted] = 0");

        builder.HasOne(x => x.Course)
            .WithMany(x => x.Reviews)
            .HasForeignKey(x => x.CourseId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}







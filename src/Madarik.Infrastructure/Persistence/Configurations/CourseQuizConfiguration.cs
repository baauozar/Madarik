using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class CourseQuizConfiguration : IEntityTypeConfiguration<CourseQuiz>
{
    public void Configure(EntityTypeBuilder<CourseQuiz> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.TitleEn).IsRequired().HasMaxLength(200);
        builder.Property(x => x.TitleAr).IsRequired().HasMaxLength(200);
        builder.Property(x => x.CooldownSeconds);
        builder.ToTable(t => t.HasCheckConstraint("CK_CourseQuizzes_CooldownSeconds", "[CooldownSeconds] IS NULL OR ([CooldownSeconds] >= 0 AND [CooldownSeconds] <= 86400)"));
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.CourseSection)
            .WithMany()
            .HasForeignKey(x => x.CourseSectionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

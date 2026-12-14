using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class LectureQuestionConfiguration : IEntityTypeConfiguration<LectureQuestion>
{
    public void Configure(EntityTypeBuilder<LectureQuestion> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.AuthorUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.AuthorName).IsRequired().HasMaxLength(150);
        builder.Property(x => x.QuestionText).IsRequired().HasMaxLength(2000);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        // 4.5 Index for fast paging of lecture questions ordered by CreatedAtUtc
        builder.HasIndex(x => new { x.CourseLectureId, x.IsHidden, x.CreatedAtUtc });

        builder.HasOne(x => x.CourseLecture)
            .WithMany()
            .HasForeignKey(x => x.CourseLectureId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

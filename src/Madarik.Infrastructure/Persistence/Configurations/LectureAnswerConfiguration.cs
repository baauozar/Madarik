using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class LectureAnswerConfiguration : IEntityTypeConfiguration<LectureAnswer>
{
    public void Configure(EntityTypeBuilder<LectureAnswer> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.AuthorUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.AuthorName).IsRequired().HasMaxLength(150);
        builder.Property(x => x.AnswerText).IsRequired().HasMaxLength(2000);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.LectureQuestion)
            .WithMany(q => q.Answers)
            .HasForeignKey(x => x.LectureQuestionId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

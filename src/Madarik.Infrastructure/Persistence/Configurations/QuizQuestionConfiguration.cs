using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class QuizQuestionConfiguration : IEntityTypeConfiguration<QuizQuestion>
{
    public void Configure(EntityTypeBuilder<QuizQuestion> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.QuestionTextEn).IsRequired().HasMaxLength(600);
        builder.Property(x => x.QuestionTextAr).IsRequired().HasMaxLength(600);
        builder.Property(x => x.OptionA).IsRequired().HasMaxLength(300);
        builder.Property(x => x.OptionB).IsRequired().HasMaxLength(300);
        builder.Property(x => x.OptionC).IsRequired().HasMaxLength(300);
        builder.Property(x => x.OptionD).IsRequired().HasMaxLength(300);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasOne(x => x.CourseQuiz)
            .WithMany(q => q.Questions)
            .HasForeignKey(x => x.CourseQuizId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

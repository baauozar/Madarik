using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class StudyGoalConfiguration : IEntityTypeConfiguration<StudyGoal>
{
    public void Configure(EntityTypeBuilder<StudyGoal> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.StudentUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.RowVersion).IsRowVersion();
        builder.HasIndex(x => x.StudentUserId).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_StudyGoals_DaysPerWeek", "[DaysPerWeek] BETWEEN 3 AND 7"));
    }
}

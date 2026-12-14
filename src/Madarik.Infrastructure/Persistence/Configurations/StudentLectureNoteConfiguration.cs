using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class StudentLectureNoteConfiguration : IEntityTypeConfiguration<StudentLectureNote>
{
    public void Configure(EntityTypeBuilder<StudentLectureNote> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudentUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.NoteContent).IsRequired().HasMaxLength(2000);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.CourseLectureId, x.StudentUserId });
        builder.HasIndex(x => new { x.StudentUserId, x.CreatedAtUtc }); // "my notes": all of a student's notes, newest first

        builder.HasOne(x => x.CourseLecture)
            .WithMany()
            .HasForeignKey(x => x.CourseLectureId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

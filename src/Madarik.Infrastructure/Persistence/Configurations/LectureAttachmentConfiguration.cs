using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class LectureAttachmentConfiguration : IEntityTypeConfiguration<LectureAttachment>
{
    public void Configure(EntityTypeBuilder<LectureAttachment> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.TitleEn).IsRequired().HasMaxLength(200);
        builder.Property(x => x.TitleAr).IsRequired().HasMaxLength(200);
        builder.Property(x => x.FileUrl).IsRequired().HasMaxLength(500);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.CourseLectureId);

        builder.HasOne(x => x.CourseLecture)
            .WithMany()
            .HasForeignKey(x => x.CourseLectureId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

/// <summary>Messages of the course discussion room (CourseChatHub). The length = the hub limit (1000 characters).</summary>
public sealed class CourseChatRoomMessageConfiguration : IEntityTypeConfiguration<CourseChatRoomMessage>
{
    public void Configure(EntityTypeBuilder<CourseChatRoomMessage> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.SenderUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.SenderName).IsRequired().HasMaxLength(150);
        builder.Property(x => x.MessageText).IsRequired().HasMaxLength(1000);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);

        builder.HasOne(x => x.Course)
            .WithMany()
            .HasForeignKey(x => x.CourseId)
            .OnDelete(DeleteBehavior.Cascade);

        // Loading the latest messages of a course room
        builder.HasIndex(x => new { x.CourseId, x.CreatedAtUtc });
    }
}

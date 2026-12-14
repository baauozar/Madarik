using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

/// <summary>Reports of blog comments and lounge messages. The item is referenced by id, without a foreign key.</summary>
public sealed class ContentReportConfiguration : IEntityTypeConfiguration<ContentReport>
{
    public void Configure(EntityTypeBuilder<ContentReport> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.ReporterUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.Note).HasMaxLength(ContentReport.MaxNoteLength);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        // One report per person and item (a second report is accepted silently).
        builder.HasIndex(x => new { x.Target, x.TargetId, x.ReporterUserId }).IsUnique();
        // The moderation list: open reports, newest first; an instructor's view filters by course.
        builder.HasIndex(x => new { x.Status, x.ReportedAtUtc });
        builder.HasIndex(x => new { x.CourseId, x.Status });
        builder.HasIndex(x => new { x.ReporterUserId, x.ReportedAtUtc });
    }
}

using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class ProjectSubmissionConfiguration : IEntityTypeConfiguration<ProjectSubmission>
{
    public void Configure(EntityTypeBuilder<ProjectSubmission> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudentUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.StudentName).IsRequired().HasMaxLength(150);
        builder.Property(x => x.GitHubRepositoryUrl).IsRequired().HasMaxLength(500);
        builder.Property(x => x.StudentNotes).HasMaxLength(1500);
        builder.Property(x => x.InstructorFeedback).HasMaxLength(2000);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => x.EnrollmentId);

        builder.HasOne(x => x.Enrollment)
            .WithMany(e => e.ProjectSubmissions) // without it EF creates a shadow column EnrollmentId1
            .HasForeignKey(x => x.EnrollmentId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

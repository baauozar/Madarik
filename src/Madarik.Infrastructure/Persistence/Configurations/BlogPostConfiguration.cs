using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations
{
    public sealed class BlogPostConfiguration : IEntityTypeConfiguration<BlogPost>
    {
        public void Configure(EntityTypeBuilder<BlogPost> builder)
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.TitleEn).IsRequired().HasMaxLength(200);
            builder.Property(x => x.TitleAr).IsRequired().HasMaxLength(200);
            builder.Property(x => x.Slug).IsRequired().HasMaxLength(200);
            builder.Property(x => x.ExcerptEn).IsRequired().HasMaxLength(500);
            builder.Property(x => x.ExcerptAr).IsRequired().HasMaxLength(500);
            builder.Property(x => x.SearchText).IsRequired();
            builder.Property(x => x.ContentHtmlEn).IsRequired().HasMaxLength(50000);
            builder.Property(x => x.ContentHtmlAr).IsRequired().HasMaxLength(50000);
            builder.Property(x => x.CoverImageUrl).IsRequired().HasMaxLength(500);
            builder.Property(x => x.AuthorName).IsRequired().HasMaxLength(100);
            builder.Property(x => x.AuthorNameAr).IsRequired().HasMaxLength(100).HasDefaultValue(string.Empty);
            builder.Property(x => x.AuthorAvatarUrl).HasMaxLength(500);
            builder.Property(x => x.AuthorBioEn).IsRequired().HasMaxLength(1000);
            builder.Property(x => x.AuthorBioAr).IsRequired().HasMaxLength(1000);
            builder.Property(x => x.CreatedBy).HasMaxLength(256);
            builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
            builder.Property(x => x.RowVersion).IsRowVersion();

            builder.HasIndex(x => x.Slug)
                .IsUnique()
                .HasFilter("[IsDeleted] = 0");

            builder.HasIndex(x => x.PublishedAtUtc);

            builder.HasOne(x => x.Category)
                .WithMany()
                .HasForeignKey(x => x.CategoryId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasQueryFilter(x => !x.IsDeleted);
        }
    }

}

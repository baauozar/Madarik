using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations
{
    public sealed class TestimonialConfiguration : IEntityTypeConfiguration<Testimonial>
    {
        public void Configure(EntityTypeBuilder<Testimonial> builder)
        {
            builder.HasKey(x => x.Id);
            builder.Property(x => x.StudentNameEn).IsRequired().HasMaxLength(120);
            builder.Property(x => x.StudentNameAr).IsRequired().HasMaxLength(120);
            builder.Property(x => x.QuoteEn).IsRequired().HasMaxLength(1000);
            builder.Property(x => x.QuoteAr).IsRequired().HasMaxLength(1000);
            builder.Property(x => x.AvatarUrl).HasMaxLength(500);
            builder.Property(x => x.CreatedBy).HasMaxLength(256);
            builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
            builder.Property(x => x.RowVersion).IsRowVersion();

            builder.HasQueryFilter(x => !x.IsDeleted);
        }
    }

}

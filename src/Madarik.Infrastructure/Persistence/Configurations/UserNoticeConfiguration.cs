using Madarik.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class UserNoticeConfiguration : IEntityTypeConfiguration<UserNotice>
{
    public void Configure(EntityTypeBuilder<UserNotice> builder)
    {
        builder.HasKey(x => x.Id);
        builder.Property(x => x.RecipientUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.Kind).IsRequired().HasMaxLength(40);
        builder.Property(x => x.TextEn).IsRequired().HasMaxLength(UserNotice.MaxTextLength);
        builder.Property(x => x.TextAr).IsRequired().HasMaxLength(UserNotice.MaxTextLength);
        builder.Property(x => x.LinkPath).HasMaxLength(UserNotice.MaxLinkLength);
        builder.Property(x => x.RowVersion).IsRowVersion();

        // The bell and the page: a user's newest notices; the unread count; housekeeping by age.
        builder.HasIndex(x => new { x.RecipientUserId, x.CreatedAtUtc });
        builder.HasIndex(x => new { x.RecipientUserId, x.ReadAtUtc });
        builder.HasIndex(x => x.CreatedAtUtc);
    }
}

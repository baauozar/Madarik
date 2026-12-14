using Madarik.Domain.Entities;
using Madarik.Domain.Enums;
using Madarik.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.HasKey(x => x.Id);

        builder.Property(x => x.StudentUserId).IsRequired().HasMaxLength(450);
        builder.Property(x => x.Amount).HasPrecision(18, 2);
        builder.Property(x => x.PaymentReference).HasMaxLength(150);
        builder.Property(x => x.BuyerEmail).HasMaxLength(256);
        builder.Property(x => x.AppliedCouponCode).HasMaxLength(64);
        builder.Property(x => x.CreatedBy).HasMaxLength(256);
        builder.Property(x => x.LastModifiedBy).HasMaxLength(256);
        builder.Property(x => x.RowVersion).IsRowVersion();

        builder.HasIndex(x => new { x.StudentUserId, x.CourseId, x.Status });

        // 1.3 Filtered unique index: at most ONE Paid order per (StudentUserId, CourseId)
        builder.HasIndex(x => new { x.StudentUserId, x.CourseId })
            .HasFilter($"[{nameof(Order.Status)}] = {(int)OrderStatus.Paid} AND [{nameof(Order.IsDeleted)}] = 0")
            .IsUnique()
            .HasDatabaseName("UX_Orders_Student_Course_Paid");

        builder.HasOne<ApplicationUser>()
            .WithMany()
            .HasForeignKey(x => x.StudentUserId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(x => x.Course)
            .WithMany()
            .HasForeignKey(x => x.CourseId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasQueryFilter(x => !x.IsDeleted);
    }
}

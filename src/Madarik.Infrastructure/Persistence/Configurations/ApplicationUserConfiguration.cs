using Madarik.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Madarik.Infrastructure.Persistence.Configurations;

public sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        // Every sign-up counts the unconfirmed accounts of the last hour (RegistrationOptions cap); confirmed accounts
        // leave the index.
        builder.HasIndex(u => u.CreatedAtUtc)
            .HasDatabaseName("IX_AspNetUsers_Unconfirmed_CreatedAtUtc")
            .HasFilter("[EmailConfirmed] = 0");
    }
}

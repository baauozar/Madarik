using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ClearPendingAuthenticatorKeys : Migration
    {
        // Data only. Opening /account/security used to create an authenticator key for every visitor of the page, and
        // turning 2FA off or an admin reset created a new one. A key now exists only while 2FA is on or while a setup
        // that passed the password check is pending, so the keys of accounts with 2FA off are removed. ProtectedUserStore
        // encrypts the value; the row is found by its provider and name, so nothing is decrypted.
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE t
                FROM [AspNetUserTokens] AS t
                INNER JOIN [AspNetUsers] AS u ON u.[Id] = t.[UserId]
                WHERE t.[LoginProvider] = N'[AspNetUserStore]'
                  AND t.[Name] = N'AuthenticatorKey'
                  AND u.[TwoFactorEnabled] = CAST(0 AS bit);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The removed keys were never confirmed and cannot be restored; the setup step creates a new one.
        }
    }
}

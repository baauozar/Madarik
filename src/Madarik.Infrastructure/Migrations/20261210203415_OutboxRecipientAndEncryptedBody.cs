using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OutboxRecipientAndEncryptedBody : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Recipient",
                table: "OutboxMessages",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            // Mail already queued gets its recipient from the body, before SensitiveDataProtectionUpgrade encrypts it at
            // the next start (an encrypted body is not JSON and is skipped): account erasure finds that mail by address.
            migrationBuilder.Sql(DeferredSql.Exec("""
                UPDATE [OutboxMessages]
                SET [Recipient] = LEFT(LOWER(LTRIM(RTRIM(JSON_VALUE([ContentJson], '$.ToEmail')))), 256)
                WHERE [Type] = N'EmailRequestedDomainEvent' AND [Recipient] IS NULL AND ISJSON([ContentJson]) = 1;
                """));

            migrationBuilder.CreateIndex(
                name: "IX_OutboxMessages_Recipient",
                table: "OutboxMessages",
                column: "Recipient",
                filter: "[Recipient] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_OutboxMessages_Recipient",
                table: "OutboxMessages");

            migrationBuilder.DropColumn(
                name: "Recipient",
                table: "OutboxMessages");
        }
    }
}

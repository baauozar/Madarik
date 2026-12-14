using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StudentMessagesAndOfficialEmails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedAtUtc",
                table: "ContactMessages",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "OrderId",
                table: "ContactMessages",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SenderUserId",
                table: "ContactMessages",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Status",
                table: "ContactMessages",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Topic",
                table: "ContactMessages",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "OfficialEmails",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SentByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    ToEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    Subject = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Body = table.Column<string>(type: "nvarchar(max)", maxLength: -1, nullable: false),
                    Language = table.Column<int>(type: "int", nullable: false),
                    Direction = table.Column<int>(type: "int", nullable: false),
                    Priority = table.Column<int>(type: "int", nullable: false),
                    IsTest = table.Column<bool>(type: "bit", nullable: false),
                    ContactMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    OutboxMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Status = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                    SendNonce = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CreatedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    LastModifiedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastModifiedBy = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OfficialEmails", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OfficialEmails_ContactMessages_ContactMessageId",
                        column: x => x.ContactMessageId,
                        principalTable: "ContactMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ContactMessages_SenderUserId_CreatedAtUtc",
                table: "ContactMessages",
                columns: new[] { "SenderUserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ContactMessages_Status_CreatedAtUtc",
                table: "ContactMessages",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_ContactMessages_OpenPerOrder",
                table: "ContactMessages",
                column: "OrderId",
                unique: true,
                filter: "[OrderId] IS NOT NULL AND [Status] < 2 AND [IsDeleted] = 0");

            migrationBuilder.CreateIndex(
                name: "IX_OfficialEmails_ContactMessageId",
                table: "OfficialEmails",
                column: "ContactMessageId");

            migrationBuilder.CreateIndex(
                name: "IX_OfficialEmails_CreatedAtUtc",
                table: "OfficialEmails",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_OfficialEmails_SendNonce",
                table: "OfficialEmails",
                column: "SendNonce",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OfficialEmails_SentByUserId_CreatedAtUtc",
                table: "OfficialEmails",
                columns: new[] { "SentByUserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OfficialEmails_ToEmail",
                table: "OfficialEmails",
                column: "ToEmail");

            migrationBuilder.AddForeignKey(
                name: "FK_ContactMessages_Orders_OrderId",
                table: "ContactMessages",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ContactMessages_Orders_OrderId",
                table: "ContactMessages");

            migrationBuilder.DropTable(
                name: "OfficialEmails");

            migrationBuilder.DropIndex(
                name: "IX_ContactMessages_SenderUserId_CreatedAtUtc",
                table: "ContactMessages");

            migrationBuilder.DropIndex(
                name: "IX_ContactMessages_Status_CreatedAtUtc",
                table: "ContactMessages");

            migrationBuilder.DropIndex(
                name: "UX_ContactMessages_OpenPerOrder",
                table: "ContactMessages");

            migrationBuilder.DropColumn(
                name: "ClosedAtUtc",
                table: "ContactMessages");

            migrationBuilder.DropColumn(
                name: "OrderId",
                table: "ContactMessages");

            migrationBuilder.DropColumn(
                name: "SenderUserId",
                table: "ContactMessages");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "ContactMessages");

            migrationBuilder.DropColumn(
                name: "Topic",
                table: "ContactMessages");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AuditLogIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditLogs_AdminUserId_OccurredAtUtc",
                table: "AdminAuditLogs",
                columns: new[] { "AdminUserId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AdminAuditLogs_TargetEntity_OccurredAtUtc",
                table: "AdminAuditLogs",
                columns: new[] { "TargetEntity", "OccurredAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AdminAuditLogs_AdminUserId_OccurredAtUtc",
                table: "AdminAuditLogs");

            migrationBuilder.DropIndex(
                name: "IX_AdminAuditLogs_TargetEntity_OccurredAtUtc",
                table: "AdminAuditLogs");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddUnconfirmedSignupIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_Unconfirmed_CreatedAtUtc",
                table: "AspNetUsers",
                column: "CreatedAtUtc",
                filter: "[EmailConfirmed] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_Unconfirmed_CreatedAtUtc",
                table: "AspNetUsers");
        }
    }
}

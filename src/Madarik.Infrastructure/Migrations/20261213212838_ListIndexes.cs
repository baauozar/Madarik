using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ListIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_InstructorApplications_Status_CreatedAtUtc",
                table: "InstructorApplications",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Enrollments_EnrolledAtUtc",
                table: "Enrollments",
                column: "EnrolledAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InstructorApplications_Status_CreatedAtUtc",
                table: "InstructorApplications");

            migrationBuilder.DropIndex(
                name: "IX_Enrollments_EnrolledAtUtc",
                table: "Enrollments");
        }
    }
}

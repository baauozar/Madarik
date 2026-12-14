using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ReviewPerStudentAndEditVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CourseReviews_CourseId_ReviewerUserId",
                table: "CourseReviews");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "InstructorProfiles");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Courses");

            migrationBuilder.AddColumn<Guid>(
                name: "EditVersion",
                table: "InstructorProfiles",
                type: "uniqueidentifier",
                nullable: false,
                defaultValueSql: "NEWID()"); // existing rows need a version; the app writes its own from then on

            migrationBuilder.AddColumn<Guid>(
                name: "EditVersion",
                table: "Courses",
                type: "uniqueidentifier",
                nullable: false,
                defaultValueSql: "NEWID()"); // existing rows need a version; the app writes its own from then on

            // Duplicates left by an earlier double submit: keep the newest review per student, soft-delete the rest.
            migrationBuilder.Sql("""
                WITH ranked AS (
                    SELECT Id, ROW_NUMBER() OVER (PARTITION BY CourseId, ReviewerUserId ORDER BY CreatedAtUtc DESC, Id DESC) AS rn
                    FROM CourseReviews
                    WHERE ReviewerUserId IS NOT NULL AND IsDeleted = 0)
                UPDATE CourseReviews SET IsDeleted = 1, DeletedAtUtc = SYSUTCDATETIME()
                WHERE Id IN (SELECT Id FROM ranked WHERE rn > 1);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_CourseReviews_CourseId_ReviewerUserId",
                table: "CourseReviews",
                columns: new[] { "CourseId", "ReviewerUserId" },
                unique: true,
                filter: "[ReviewerUserId] IS NOT NULL AND [IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CourseReviews_CourseId_ReviewerUserId",
                table: "CourseReviews");

            migrationBuilder.DropColumn(
                name: "EditVersion",
                table: "InstructorProfiles");

            migrationBuilder.DropColumn(
                name: "EditVersion",
                table: "Courses");

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "InstructorProfiles",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Courses",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.CreateIndex(
                name: "IX_CourseReviews_CourseId_ReviewerUserId",
                table: "CourseReviews",
                columns: new[] { "CourseId", "ReviewerUserId" });
        }
    }
}

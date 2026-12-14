using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class OneInstructorProfilePerAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InstructorProfiles_ApplicationUserId",
                table: "InstructorProfiles");

            // A second profile for one account (approval after a manual role grant) is set aside before the index:
            // the account keeps the profile that has courses, else the oldest one.
            migrationBuilder.Sql("""
                WITH ranked AS (
                    SELECT p.[Id], ROW_NUMBER() OVER (
                        PARTITION BY p.[ApplicationUserId]
                        ORDER BY CASE WHEN EXISTS (SELECT 1 FROM [Courses] c WHERE c.[InstructorProfileId] = p.[Id]) THEN 0 ELSE 1 END,
                                 p.[CreatedAtUtc], p.[Id]) AS rn
                    FROM [InstructorProfiles] p
                    WHERE p.[ApplicationUserId] IS NOT NULL AND p.[IsDeleted] = 0)
                UPDATE [InstructorProfiles] SET [IsDeleted] = 1
                WHERE [Id] IN (SELECT [Id] FROM ranked WHERE rn > 1);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_InstructorProfiles_ApplicationUserId",
                table: "InstructorProfiles",
                column: "ApplicationUserId",
                unique: true,
                filter: "[ApplicationUserId] IS NOT NULL AND [IsDeleted] = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_InstructorProfiles_ApplicationUserId",
                table: "InstructorProfiles");

            migrationBuilder.CreateIndex(
                name: "IX_InstructorProfiles_ApplicationUserId",
                table: "InstructorProfiles",
                column: "ApplicationUserId");
        }
    }
}

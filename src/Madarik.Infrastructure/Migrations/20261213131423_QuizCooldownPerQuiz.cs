using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class QuizCooldownPerQuiz : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "CooldownSeconds",
                table: "CourseQuizzes",
                type: "int",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_CourseQuizzes_CooldownSeconds",
                table: "CourseQuizzes",
                sql: "[CooldownSeconds] IS NULL OR ([CooldownSeconds] >= 0 AND [CooldownSeconds] <= 86400)");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_CourseQuizzes_CooldownSeconds",
                table: "CourseQuizzes");

            migrationBuilder.DropColumn(
                name: "CooldownSeconds",
                table: "CourseQuizzes");
        }
    }
}

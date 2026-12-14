using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SearchTextLearningRulesAndListIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CapstoneBriefAr",
                table: "Courses",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CapstoneBriefEn",
                table: "Courses",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CapstoneEnabled",
                table: "Courses",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "Courses",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<bool>(
                name: "SequentialLectures",
                table: "Courses",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "SearchText",
                table: "BlogPosts",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "");

            // Search text for existing rows, with the same rules as ArabicSearchNormalizer (the entity writes it for new rows).
            migrationBuilder.Sql(DeferredSql.Exec($"UPDATE [Courses] SET [SearchText] = {Normalized("CONCAT_WS(N' ', [TitleEn], [TitleAr], [DescriptionEn], [DescriptionAr])")};"));
            migrationBuilder.Sql(DeferredSql.Exec($"UPDATE [BlogPosts] SET [SearchText] = {Normalized("CONCAT_WS(N' ', [TitleEn], [TitleAr], [ExcerptEn], [ExcerptAr])")};"));

            // Courses whose students already submitted a final project before it became a per-course option keep it on, with a general brief.
            migrationBuilder.Sql(DeferredSql.Exec("""
                UPDATE c SET
                    [CapstoneEnabled] = 1,
                    [CapstoneBriefEn] = N'Build a project that applies what this course teaches, then submit its repository for your instructor to review.',
                    [CapstoneBriefAr] = N'ابنِ مشروعاً يطبّق ما يعلّمه هذا المسار، ثم سلّم مستودعه ليراجعه المدرّس.'
                FROM [Courses] c
                WHERE EXISTS (SELECT 1 FROM [ProjectSubmissions] p JOIN [Enrollments] e ON e.[Id] = p.[EnrollmentId] WHERE e.[CourseId] = c.[Id]);
                """));

            migrationBuilder.CreateIndex(
                name: "IX_StudentLectureNotes_StudentUserId_CreatedAtUtc",
                table: "StudentLectureNotes",
                columns: new[] { "StudentUserId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_BlogComments_IsApproved_CreatedAtUtc",
                table: "BlogComments",
                columns: new[] { "IsApproved", "CreatedAtUtc" });
        }

        /// <summary>A SQL expression matching ArabicSearchNormalizer: drops diacritics and tatweel, unifies alef, teh marbuta and yeh forms, and lower-cases.</summary>
        private static string Normalized(string expression)
        {
            // TRANSLATE maps character for character (SQL Server 2017+): diacritics become NCHAR(1), then one REPLACE removes them.
            var from = new System.Text.StringBuilder();
            var to = new System.Text.StringBuilder();
            for (var c = 'ً'; c <= 'ٟ'; c++)
            {
                from.Append(c);
                to.Append('');
            }
            from.Append("ٰـ");
            to.Append("");
            from.Append("أإآٱةىؤئ");
            to.Append("ااااهيوي");

            return $"REPLACE(TRANSLATE(LOWER({expression}) COLLATE Latin1_General_100_BIN2, N'{from}', N'{to}'), NCHAR(1), N'')";
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StudentLectureNotes_StudentUserId_CreatedAtUtc",
                table: "StudentLectureNotes");

            migrationBuilder.DropIndex(
                name: "IX_BlogComments_IsApproved_CreatedAtUtc",
                table: "BlogComments");

            migrationBuilder.DropColumn(
                name: "CapstoneBriefAr",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "CapstoneBriefEn",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "CapstoneEnabled",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "SequentialLectures",
                table: "Courses");

            migrationBuilder.DropColumn(
                name: "SearchText",
                table: "BlogPosts");
        }
    }
}

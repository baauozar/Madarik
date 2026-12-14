using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class NullableAvatarUrls : Migration
    {
        // "No photo" is now NULL; the page renders the initial-letter avatar (AvatarTagHelper).
        private const string OldDefault = "/img/avatars/default-avatar.svg";

        // Down restores what the code wrote before: the default path, or "" where reviews and testimonials stored no photo.
        private static readonly (string Table, string Column, string NoPhotoBefore)[] AvatarColumns =
        [
            ("InstructorProfiles", "PhotoUrl", OldDefault),
            ("CourseReviews", "ReviewerAvatarUrl", ""),
            ("BlogComments", "AvatarUrl", OldDefault),
            ("BlogPosts", "AuthorAvatarUrl", OldDefault),
            ("Testimonials", "AvatarUrl", ""),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "AvatarUrl",
                table: "Testimonials",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "PhotoUrl",
                table: "InstructorProfiles",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "ReviewerAvatarUrl",
                table: "CourseReviews",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "AuthorAvatarUrl",
                table: "BlogPosts",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500);

            migrationBuilder.AlterColumn<string>(
                name: "AvatarUrl",
                table: "BlogComments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500);

            foreach (var (table, column, _) in AvatarColumns)
                migrationBuilder.Sql($"UPDATE [{table}] SET [{column}] = NULL WHERE [{column}] = N'{OldDefault}' OR LTRIM(RTRIM([{column}])) = N'';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var (table, column, noPhotoBefore) in AvatarColumns)
                migrationBuilder.Sql($"UPDATE [{table}] SET [{column}] = N'{noPhotoBefore}' WHERE [{column}] IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "AvatarUrl",
                table: "Testimonials",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "PhotoUrl",
                table: "InstructorProfiles",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "ReviewerAvatarUrl",
                table: "CourseReviews",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AuthorAvatarUrl",
                table: "BlogPosts",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "AvatarUrl",
                table: "BlogComments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(500)",
                oldMaxLength: 500,
                oldNullable: true);
        }
    }
}

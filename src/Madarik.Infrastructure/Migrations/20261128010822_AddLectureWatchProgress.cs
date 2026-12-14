using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddLectureWatchProgress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "LectureWatchProgress",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnrollmentId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CourseLectureId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlayedSeconds = table.Column<int>(type: "int", nullable: false),
                    LastPositionSecond = table.Column<int>(type: "int", nullable: false),
                    LastBeatAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    DeletedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DeletedBy = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LectureWatchProgress", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LectureWatchProgress_CourseLectures_CourseLectureId",
                        column: x => x.CourseLectureId,
                        principalTable: "CourseLectures",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LectureWatchProgress_Enrollments_EnrollmentId",
                        column: x => x.EnrollmentId,
                        principalTable: "Enrollments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LectureWatchProgress_CourseLectureId",
                table: "LectureWatchProgress",
                column: "CourseLectureId");

            migrationBuilder.CreateIndex(
                name: "IX_LectureWatchProgress_EnrollmentId_CourseLectureId",
                table: "LectureWatchProgress",
                columns: new[] { "EnrollmentId", "CourseLectureId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LectureWatchProgress");
        }
    }
}

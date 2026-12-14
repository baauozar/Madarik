using Madarik.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Madarik.Infrastructure.Migrations
{
    /// <summary>Data only: see <see cref="SetAsideProfileRepair"/>.</summary>
    public partial class MoveCoursesOffSetAsideProfiles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            var utcNow = migrationBuilder.ActiveProvider == "Microsoft.EntityFrameworkCore.SqlServer" ? "SYSUTCDATETIME()" : "CURRENT_TIMESTAMP";
            migrationBuilder.Sql(SetAsideProfileRepair.Sql(utcNow));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Nothing to undo: putting courses back on a deleted profile would hide them again.
        }
    }
}

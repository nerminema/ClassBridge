using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class WorkspaceAttendanceRules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AttendanceThreshold",
                table: "Workspaces",
                type: "int",
                nullable: false,
                defaultValue: 85);

            migrationBuilder.AddColumn<string>(
                name: "TimeZoneId",
                table: "Workspaces",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "Africa/Cairo");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AttendanceThreshold",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "TimeZoneId",
                table: "Workspaces");
        }
    }
}

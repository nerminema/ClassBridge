using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddCommunityChat : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StaffChats_WorkspaceId",
                table: "StaffChats");

            migrationBuilder.AlterColumn<int>(
                name: "WorkspaceId",
                table: "StaffChats",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<bool>(
                name: "IsCommunity",
                table: "StaffChats",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_StaffChats_WorkspaceId",
                table: "StaffChats",
                column: "WorkspaceId",
                unique: true,
                filter: "[WorkspaceId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_StaffChats_WorkspaceId",
                table: "StaffChats");

            migrationBuilder.DropColumn(
                name: "IsCommunity",
                table: "StaffChats");

            migrationBuilder.AlterColumn<int>(
                name: "WorkspaceId",
                table: "StaffChats",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_StaffChats_WorkspaceId",
                table: "StaffChats",
                column: "WorkspaceId",
                unique: true);
        }
    }
}

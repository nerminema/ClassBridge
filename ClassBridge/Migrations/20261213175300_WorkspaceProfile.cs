using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class WorkspaceProfile : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Address",
                table: "Workspaces",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactEmail",
                table: "Workspaces",
                type: "nvarchar(254)",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ContactPhone",
                table: "Workspaces",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "LogoPng",
                table: "Workspaces",
                type: "varbinary(max)",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SettingsVersion",
                table: "Workspaces",
                type: "uniqueidentifier",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Address",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "ContactEmail",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "ContactPhone",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "LogoPng",
                table: "Workspaces");

            migrationBuilder.DropColumn(
                name: "SettingsVersion",
                table: "Workspaces");
        }
    }
}

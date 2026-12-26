using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class QuizLeaveTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "FlaggedAtUtc",
                table: "Students",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AwaySeconds",
                table: "QuizAttempts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "AwaySinceUtc",
                table: "QuizAttempts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FlaggedAtUtc",
                table: "QuizAttempts",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "LastLeaveKey",
                table: "QuizAttempts",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LeaveCount",
                table: "QuizAttempts",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FlaggedAtUtc",
                table: "Students");

            migrationBuilder.DropColumn(
                name: "AwaySeconds",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "AwaySinceUtc",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "FlaggedAtUtc",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "LastLeaveKey",
                table: "QuizAttempts");

            migrationBuilder.DropColumn(
                name: "LeaveCount",
                table: "QuizAttempts");
        }
    }
}

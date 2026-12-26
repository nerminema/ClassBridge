using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddQrAttendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "DurationSeconds",
                table: "LessonMaterials",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AttendanceForLessonId",
                table: "ClassSessions",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Method",
                table: "AttendanceRecords",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "LessonWatches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    WorkspaceId = table.Column<int>(type: "int", nullable: false),
                    LessonId = table.Column<int>(type: "int", nullable: false),
                    StudentId = table.Column<int>(type: "int", nullable: false),
                    WatchedMs = table.Column<int>(type: "int", nullable: false),
                    LastSeenAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LessonWatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LessonWatches_Lessons_LessonId",
                        column: x => x.LessonId,
                        principalTable: "Lessons",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LessonWatches_Students_StudentId",
                        column: x => x.StudentId,
                        principalTable: "Students",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LessonWatches_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClassSessions_AttendanceForLessonId_GroupId",
                table: "ClassSessions",
                columns: new[] { "AttendanceForLessonId", "GroupId" },
                unique: true,
                filter: "[AttendanceForLessonId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_LessonWatches_LessonId_StudentId",
                table: "LessonWatches",
                columns: new[] { "LessonId", "StudentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LessonWatches_StudentId",
                table: "LessonWatches",
                column: "StudentId");

            migrationBuilder.CreateIndex(
                name: "IX_LessonWatches_WorkspaceId",
                table: "LessonWatches",
                column: "WorkspaceId");

            migrationBuilder.AddForeignKey(
                name: "FK_ClassSessions_Lessons_AttendanceForLessonId",
                table: "ClassSessions",
                column: "AttendanceForLessonId",
                principalTable: "Lessons",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ClassSessions_Lessons_AttendanceForLessonId",
                table: "ClassSessions");

            migrationBuilder.DropTable(
                name: "LessonWatches");

            migrationBuilder.DropIndex(
                name: "IX_ClassSessions_AttendanceForLessonId_GroupId",
                table: "ClassSessions");

            migrationBuilder.DropColumn(
                name: "DurationSeconds",
                table: "LessonMaterials");

            migrationBuilder.DropColumn(
                name: "AttendanceForLessonId",
                table: "ClassSessions");

            migrationBuilder.DropColumn(
                name: "Method",
                table: "AttendanceRecords");
        }
    }
}

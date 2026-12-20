using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddEbookHomework : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AssignmentId",
                table: "EbookAttempts",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EbookId",
                table: "Assignments",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EbookPages",
                table: "Assignments",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_EbookAttempts_AssignmentId",
                table: "EbookAttempts",
                column: "AssignmentId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_EbookAttempts_AssignmentId",
                table: "EbookAttempts");

            migrationBuilder.DropColumn(
                name: "AssignmentId",
                table: "EbookAttempts");

            migrationBuilder.DropColumn(
                name: "EbookId",
                table: "Assignments");

            migrationBuilder.DropColumn(
                name: "EbookPages",
                table: "Assignments");
        }
    }
}

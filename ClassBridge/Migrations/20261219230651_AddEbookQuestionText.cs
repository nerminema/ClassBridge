using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddEbookQuestionText : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "QuestionText",
                table: "EbookFields",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "QuestionText",
                table: "EbookFields");
        }
    }
}

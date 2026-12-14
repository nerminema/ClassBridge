using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class NumberBankQuestions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_QuestionBankItems_LessonId",
                table: "QuestionBankItems");

            migrationBuilder.AddColumn<int>(
                name: "Number",
                table: "QuestionBankItems",
                type: "int",
                nullable: false,
                defaultValue: 0);

            // Number the questions that already exist, oldest first.
            migrationBuilder.Sql("""
                EXEC(N'
                WITH Numbered AS (
                    SELECT Number, ROW_NUMBER() OVER (
                        PARTITION BY LessonId ORDER BY Id) AS Position
                    FROM QuestionBankItems)
                UPDATE Numbered SET Number = Position;');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBankItems_LessonId_Number",
                table: "QuestionBankItems",
                columns: new[] { "LessonId", "Number" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_QuestionBankItems_LessonId_Number",
                table: "QuestionBankItems");

            migrationBuilder.DropColumn(
                name: "Number",
                table: "QuestionBankItems");

            migrationBuilder.CreateIndex(
                name: "IX_QuestionBankItems_LessonId",
                table: "QuestionBankItems",
                column: "LessonId");
        }
    }
}

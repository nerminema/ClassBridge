using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class PaymentPlansAndPaidLessons : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "PriceEgp",
                table: "Lessons",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BillingInterval",
                table: "Groups",
                type: "int",
                nullable: false,
                // Existing groups were all monthly (BillingInterval.Monthly).
                defaultValue: 2);

            migrationBuilder.AddColumn<int>(
                name: "LessonId",
                table: "GroupPayments",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_LessonId_StudentUserId_Status",
                table: "GroupPayments",
                columns: new[] { "LessonId", "StudentUserId", "Status" });

            migrationBuilder.AddForeignKey(
                name: "FK_GroupPayments_Lessons_LessonId",
                table: "GroupPayments",
                column: "LessonId",
                principalTable: "Lessons",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_GroupPayments_Lessons_LessonId",
                table: "GroupPayments");

            migrationBuilder.DropIndex(
                name: "IX_GroupPayments_LessonId_StudentUserId_Status",
                table: "GroupPayments");

            migrationBuilder.DropColumn(
                name: "PriceEgp",
                table: "Lessons");

            migrationBuilder.DropColumn(
                name: "BillingInterval",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "LessonId",
                table: "GroupPayments");
        }
    }
}

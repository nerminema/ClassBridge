using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentPaidBy : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PaidByUserId",
                table: "GroupPayments",
                type: "nvarchar(450)",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_PaidByUserId",
                table: "GroupPayments",
                column: "PaidByUserId");

            migrationBuilder.AddForeignKey(
                name: "FK_GroupPayments_AspNetUsers_PaidByUserId",
                table: "GroupPayments",
                column: "PaidByUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_GroupPayments_AspNetUsers_PaidByUserId",
                table: "GroupPayments");

            migrationBuilder.DropIndex(
                name: "IX_GroupPayments_PaidByUserId",
                table: "GroupPayments");

            migrationBuilder.DropColumn(
                name: "PaidByUserId",
                table: "GroupPayments");
        }
    }
}

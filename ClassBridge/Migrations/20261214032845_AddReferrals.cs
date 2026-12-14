using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddReferrals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "ReferralShareEgp",
                table: "GroupPayments",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "ReferrerUserId",
                table: "GroupPayments",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Referrers",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    SharePercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    WithdrawalMethod = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    WithdrawalDetailsProtected = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    WithdrawalUpdatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Referrers", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_Referrers_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReferralPayouts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReferrerUserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    AmountEgp = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    PaidAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PaidByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReferralPayouts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReferralPayouts_Referrers_ReferrerUserId",
                        column: x => x.ReferrerUserId,
                        principalTable: "Referrers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReferredTeachers",
                columns: table => new
                {
                    TeacherUserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ReferrerUserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    LinkedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReferredTeachers", x => x.TeacherUserId);
                    table.ForeignKey(
                        name: "FK_ReferredTeachers_AspNetUsers_TeacherUserId",
                        column: x => x.TeacherUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ReferredTeachers_Referrers_ReferrerUserId",
                        column: x => x.ReferrerUserId,
                        principalTable: "Referrers",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_ReferrerUserId",
                table: "GroupPayments",
                column: "ReferrerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReferralPayouts_ReferrerUserId",
                table: "ReferralPayouts",
                column: "ReferrerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_ReferredTeachers_ReferrerUserId",
                table: "ReferredTeachers",
                column: "ReferrerUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReferralPayouts");

            migrationBuilder.DropTable(
                name: "ReferredTeachers");

            migrationBuilder.DropTable(
                name: "Referrers");

            migrationBuilder.DropIndex(
                name: "IX_GroupPayments_ReferrerUserId",
                table: "GroupPayments");

            migrationBuilder.DropColumn(
                name: "ReferralShareEgp",
                table: "GroupPayments");

            migrationBuilder.DropColumn(
                name: "ReferrerUserId",
                table: "GroupPayments");
        }
    }
}

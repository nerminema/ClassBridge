using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddPaidGroups : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "JoinFeeEgp",
                table: "Groups",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 200m);

            migrationBuilder.AddColumn<string>(
                name: "JoinToken",
                table: "Groups",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "MinStudentsForPayout",
                table: "Groups",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTime>(
                name: "PayoutUnlockedAtUtc",
                table: "Groups",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RenewalDay",
                table: "Groups",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<DateTime>(
                name: "PaidUntilUtc",
                table: "GroupMembers",
                type: "datetime2",
                nullable: true);

            // Groups that already exist start with the minimum fee (200
            // EGP), renewal on the 1st and a minimum of one student. The
            // teacher can change all three in the group settings.
            //
            // Every group needs its own secret link, so give each existing
            // one a random token before the unique index below.
            migrationBuilder.Sql(
                "UPDATE [Groups] SET [JoinToken] = " +
                "LOWER(CONVERT(varchar(32), CRYPT_GEN_RANDOM(16), 2));");

            // Students already in a group are covered until the next 1st,
            // so nobody is locked out the moment this runs.
            migrationBuilder.Sql(
                "UPDATE [GroupMembers] SET [PaidUntilUtc] = " +
                "DATEADD(month, 1, DATEFROMPARTS(" +
                "YEAR(SYSUTCDATETIME()), MONTH(SYSUTCDATETIME()), 1)) " +
                "WHERE [Role] = 3;");

            migrationBuilder.CreateTable(
                name: "GroupPayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    GroupId = table.Column<int>(type: "int", nullable: false),
                    StudentUserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Kind = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    AmountEgp = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ProviderReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FailureReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    PeriodStartUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    PeriodEndUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                    PaidAtUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupPayments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GroupPayments_AspNetUsers_StudentUserId",
                        column: x => x.StudentUserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_GroupPayments_Groups_GroupId",
                        column: x => x.GroupId,
                        principalTable: "Groups",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Groups_JoinToken",
                table: "Groups",
                column: "JoinToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_GroupId_Status",
                table: "GroupPayments",
                columns: new[] { "GroupId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_GroupId_StudentUserId",
                table: "GroupPayments",
                columns: new[] { "GroupId", "StudentUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupPayments_StudentUserId",
                table: "GroupPayments",
                column: "StudentUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GroupPayments");

            migrationBuilder.DropIndex(
                name: "IX_Groups_JoinToken",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "JoinFeeEgp",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "JoinToken",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "MinStudentsForPayout",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "PayoutUnlockedAtUtc",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "RenewalDay",
                table: "Groups");

            migrationBuilder.DropColumn(
                name: "PaidUntilUtc",
                table: "GroupMembers");
        }
    }
}

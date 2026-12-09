using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class DefaultPayoutMinimum : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Teachers no longer choose this: every group moves to the
            // ClassBridge default of 10. Admins can change it per group.
            // Earnings already released stay released (PayoutUnlockedAtUtc
            // is not touched).
            migrationBuilder.Sql("UPDATE Groups SET MinStudentsForPayout = 10;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The teachers' old values are not kept; nothing to undo.
        }
    }
}

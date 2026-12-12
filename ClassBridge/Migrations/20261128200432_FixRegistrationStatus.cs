using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class FixRegistrationStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // SyncUserColumns was a no-op and may already be recorded as applied.
            // Preserve columns provisioned manually on existing installations.
            migrationBuilder.Sql("""
                IF COL_LENGTH(N'dbo.AspNetUsers', N'RegistrationStatus') IS NULL
                    ALTER TABLE [dbo].[AspNetUsers] ADD [RegistrationStatus] int NULL;

                IF COL_LENGTH(N'dbo.AspNetUsers', N'RequestedRole') IS NULL
                    ALTER TABLE [dbo].[AspNetUsers] ADD [RequestedRole] nvarchar(50) NULL;
                """);

            migrationBuilder.AlterColumn<int>(
                name: "RegistrationStatus",
                table: "AspNetUsers",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "RegistrationStatus",
                table: "AspNetUsers",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);
        }
    }
}

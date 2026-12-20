using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ClassBridge.Migrations
{
    /// <inheritdoc />
    public partial class AddEbookUploads : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AllowUpload",
                table: "EbookFields",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentContentType",
                table: "EbookAnswers",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentKey",
                table: "EbookAnswers",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AttachmentName",
                table: "EbookAnswers",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AllowUpload",
                table: "EbookFields");

            migrationBuilder.DropColumn(
                name: "AttachmentContentType",
                table: "EbookAnswers");

            migrationBuilder.DropColumn(
                name: "AttachmentKey",
                table: "EbookAnswers");

            migrationBuilder.DropColumn(
                name: "AttachmentName",
                table: "EbookAnswers");
        }
    }
}

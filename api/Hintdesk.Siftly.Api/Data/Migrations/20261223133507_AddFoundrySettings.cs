using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hintdesk.Siftly.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFoundrySettings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FoundryDeploymentName",
                table: "AspNetUsers",
                type: "nvarchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FoundryEncryptedApiKey",
                table: "AspNetUsers",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FoundryEndpoint",
                table: "AspNetUsers",
                type: "nvarchar(2048)",
                maxLength: 2048,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FoundryDeploymentName",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "FoundryEncryptedApiKey",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "FoundryEndpoint",
                table: "AspNetUsers");
        }
    }
}

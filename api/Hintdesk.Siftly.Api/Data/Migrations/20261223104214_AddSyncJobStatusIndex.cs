using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hintdesk.Siftly.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSyncJobStatusIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_SyncJobs_Status",
                table: "SyncJobs",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SyncJobs_Status",
                table: "SyncJobs");
        }
    }
}

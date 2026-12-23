using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Hintdesk.Siftly.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddResyncAllStaging : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CategorySnapshotJson",
                table: "SyncJobs",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ResyncStagedLabels",
                columns: table => new
                {
                    SyncJobId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EmailMessageId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CategoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Probability = table.Column<decimal>(type: "decimal(9,8)", precision: 9, scale: 8, nullable: false),
                    ModelName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    ClassifiedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResyncStagedLabels", x => new { x.SyncJobId, x.EmailMessageId, x.CategoryId });
                    table.ForeignKey(
                        name: "FK_ResyncStagedLabels_EmailMessages_EmailMessageId",
                        column: x => x.EmailMessageId,
                        principalTable: "EmailMessages",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ResyncStagedLabels_EmailMessageId",
                table: "ResyncStagedLabels",
                column: "EmailMessageId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ResyncStagedLabels");

            migrationBuilder.DropColumn(
                name: "CategorySnapshotJson",
                table: "SyncJobs");
        }
    }
}

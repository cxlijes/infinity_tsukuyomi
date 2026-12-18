using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infinity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RequestWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "UnreachableAt",
                table: "CustomerContacts",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.DropIndex(
                name: "IX_ContactTasks_RequestId",
                table: "ContactTasks");

            migrationBuilder.AddColumn<string>(
                name: "CloseOutcome",
                table: "Requests",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClosedAt",
                table: "Requests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "DuplicateOfId",
                table: "Requests",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ActorId",
                table: "Events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "KeyHash",
                table: "Events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextContactAt",
                table: "Events",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Outcome",
                table: "Events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayloadHash",
                table: "Events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "Events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RecipientId",
                table: "Events",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResultStatus",
                table: "Events",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                table: "Events",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "FinishedAt",
                table: "ContactTasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "NextAttemptAt",
                table: "ContactTasks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "RequestNote",
                columns: table => new
                {
                    EventId = table.Column<long>(type: "bigint", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RequestNote", x => x.EventId);
                    table.ForeignKey(
                        name: "FK_RequestNote_Events_EventId",
                        column: x => x.EventId,
                        principalTable: "Events",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Requests_DuplicateOfId",
                table: "Requests",
                column: "DuplicateOfId");

            migrationBuilder.CreateIndex(
                name: "IX_Requests_GroupCode_Status_AssignedManagerId",
                table: "Requests",
                columns: new[] { "GroupCode", "Status", "AssignedManagerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Events_KeyHash",
                table: "Events",
                column: "KeyHash",
                unique: true,
                filter: "\"KeyHash\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ContactTasks_DueAt",
                table: "ContactTasks",
                column: "DueAt",
                filter: "\"Status\" = 'open'");

            migrationBuilder.CreateIndex(
                name: "UX_FirstTask",
                table: "ContactTasks",
                column: "RequestId",
                unique: true,
                filter: "\"Kind\" = 'first_contact'");

            migrationBuilder.CreateIndex(
                name: "UX_OpenTask",
                table: "ContactTasks",
                column: "RequestId",
                unique: true,
                filter: "\"Status\" = 'open'");

            migrationBuilder.AddForeignKey(
                name: "FK_Requests_Requests_DuplicateOfId",
                table: "Requests",
                column: "DuplicateOfId",
                principalTable: "Requests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "UnreachableAt", table: "CustomerContacts");

            migrationBuilder.DropForeignKey(
                name: "FK_Requests_Requests_DuplicateOfId",
                table: "Requests");

            migrationBuilder.DropTable(
                name: "RequestNote");

            migrationBuilder.DropIndex(
                name: "IX_Requests_DuplicateOfId",
                table: "Requests");

            migrationBuilder.DropIndex(
                name: "IX_Requests_GroupCode_Status_AssignedManagerId",
                table: "Requests");

            migrationBuilder.DropIndex(
                name: "IX_Events_KeyHash",
                table: "Events");

            migrationBuilder.DropIndex(
                name: "IX_ContactTasks_DueAt",
                table: "ContactTasks");

            migrationBuilder.DropIndex(
                name: "UX_FirstTask",
                table: "ContactTasks");

            migrationBuilder.DropIndex(
                name: "UX_OpenTask",
                table: "ContactTasks");

            migrationBuilder.DropColumn(
                name: "CloseOutcome",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "DuplicateOfId",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "ActorId",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "KeyHash",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "NextContactAt",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "Outcome",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "PayloadHash",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "Reason",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "RecipientId",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "ResultStatus",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "Version",
                table: "Events");

            migrationBuilder.DropColumn(
                name: "FinishedAt",
                table: "ContactTasks");

            migrationBuilder.DropColumn(
                name: "NextAttemptAt",
                table: "ContactTasks");

            migrationBuilder.CreateIndex(
                name: "IX_ContactTasks_RequestId",
                table: "ContactTasks",
                column: "RequestId",
                unique: true);
        }
    }
}

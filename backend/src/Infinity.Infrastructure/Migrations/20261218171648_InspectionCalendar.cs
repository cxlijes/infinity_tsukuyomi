using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infinity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InspectionCalendar : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CalendarCommands",
                columns: table => new
                {
                    KeyHash = table.Column<string>(type: "text", nullable: false),
                    PayloadHash = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Response = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CalendarCommands", x => x.KeyHash);
                });

            migrationBuilder.CreateTable(
                name: "ResourceBlocks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Resource = table.Column<string>(type: "text", nullable: false),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ResourceBlocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Shifts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    MasterId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupCode = table.Column<string>(type: "text", nullable: false),
                    Bay = table.Column<string>(type: "text", nullable: false),
                    Equipment = table.Column<string>(type: "text", nullable: true),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DurationMinutes = table.Column<int>(type: "integer", nullable: false),
                    StepMinutes = table.Column<int>(type: "integer", nullable: false),
                    SetupMinutes = table.Column<int>(type: "integer", nullable: false),
                    CleanupMinutes = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Shifts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Shifts_AspNetUsers_MasterId",
                        column: x => x.MasterId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Plans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    VisitId = table.Column<Guid>(type: "uuid", nullable: true),
                    VisitVersion = table.Column<int>(type: "integer", nullable: false),
                    ReplacesId = table.Column<Guid>(type: "uuid", nullable: true),
                    ShiftId = table.Column<Guid>(type: "uuid", nullable: false),
                    StartsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndsAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BusyFrom = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    BusyUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    AtRisk = table.Column<bool>(type: "boolean", nullable: false),
                    NextCheckAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ArrivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FinishedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConfirmedContactId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConfirmedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plans", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Plans_CustomerContacts_ConfirmedContactId",
                        column: x => x.ConfirmedContactId,
                        principalTable: "CustomerContacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plans_Plans_ReplacesId",
                        column: x => x.ReplacesId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plans_Requests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "Requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Plans_Shifts_ShiftId",
                        column: x => x.ShiftId,
                        principalTable: "Shifts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "VisitReminders",
                columns: table => new
                {
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    HoursBefore = table.Column<int>(type: "integer", nullable: false),
                    DueAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Cancelled = table.Column<bool>(type: "boolean", nullable: false),
                    CompletedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_VisitReminders", x => new { x.PlanId, x.HoursBefore });
                    table.ForeignKey(
                        name: "FK_VisitReminders_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plans_BusyFrom_BusyUntil",
                table: "Plans",
                columns: new[] { "BusyFrom", "BusyUntil" });

            migrationBuilder.CreateIndex(
                name: "IX_Plans_ConfirmedContactId",
                table: "Plans",
                column: "ConfirmedContactId");

            migrationBuilder.CreateIndex(
                name: "IX_Plans_ReplacesId",
                table: "Plans",
                column: "ReplacesId");

            migrationBuilder.CreateIndex(
                name: "IX_Plans_ShiftId",
                table: "Plans",
                column: "ShiftId");

            migrationBuilder.CreateIndex(
                name: "IX_Plans_VisitId_VisitVersion",
                table: "Plans",
                columns: new[] { "VisitId", "VisitVersion" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_CurrentInspection",
                table: "Plans",
                column: "RequestId",
                unique: true,
                filter: "\"Status\" IN ('confirmed', 'arrived')");

            migrationBuilder.CreateIndex(
                name: "IX_ResourceBlocks_StartsAt",
                table: "ResourceBlocks",
                column: "StartsAt");

            migrationBuilder.CreateIndex(
                name: "IX_Shifts_GroupCode_StartsAt",
                table: "Shifts",
                columns: new[] { "GroupCode", "StartsAt" });

            migrationBuilder.CreateIndex(
                name: "IX_Shifts_MasterId",
                table: "Shifts",
                column: "MasterId");

            migrationBuilder.CreateIndex(
                name: "IX_VisitReminders_DueAt",
                table: "VisitReminders",
                column: "DueAt",
                filter: "NOT \"Cancelled\"");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CalendarCommands");

            migrationBuilder.DropTable(
                name: "ResourceBlocks");

            migrationBuilder.DropTable(
                name: "VisitReminders");

            migrationBuilder.DropTable(
                name: "Plans");

            migrationBuilder.DropTable(
                name: "Shifts");
        }
    }
}

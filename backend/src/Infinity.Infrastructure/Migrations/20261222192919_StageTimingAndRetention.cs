using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infinity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class StageTimingAndRetention : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ResumeShiftId",
                table: "Shifts",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RedactedAt",
                table: "Requests",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset[]>(
                name: "StageStarts",
                table: "Plans",
                type: "timestamp with time zone[]",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Shifts_ResumeShiftId",
                table: "Shifts",
                column: "ResumeShiftId");

            migrationBuilder.AddForeignKey(
                name: "FK_Shifts_Shifts_ResumeShiftId",
                table: "Shifts",
                column: "ResumeShiftId",
                principalTable: "Shifts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Shifts_Shifts_ResumeShiftId",
                table: "Shifts");

            migrationBuilder.DropIndex(
                name: "IX_Shifts_ResumeShiftId",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "ResumeShiftId",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "RedactedAt",
                table: "Requests");

            migrationBuilder.DropColumn(
                name: "StageStarts",
                table: "Plans");
        }
    }
}

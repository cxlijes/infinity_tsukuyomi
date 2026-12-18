using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Infinity.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InspectionsAndQuotes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Purpose",
                table: "Shifts",
                type: "text",
                nullable: false,
                defaultValue: "inspection");

            migrationBuilder.AddColumn<string>(
                name: "AbortReason",
                table: "Plans",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "AdmittedAt",
                table: "Plans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuoteNumber",
                table: "Plans",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "QuoteNumber",
                table: "Events",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Inspections",
                columns: table => new
                {
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    MasterId = table.Column<Guid>(type: "uuid", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                    VehicleVersion = table.Column<int>(type: "integer", nullable: false),
                    Model = table.Column<string>(type: "text", nullable: false),
                    StartedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Inspections", x => x.PlanId);
                    table.ForeignKey(
                        name: "FK_Inspections_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Inspections_Vehicles_VehicleId",
                        column: x => x.VehicleId,
                        principalTable: "Vehicles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "InspectionReports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    AuthorId = table.Column<Guid>(type: "uuid", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Findings = table.Column<string>(type: "text", nullable: false),
                    Recommendation = table.Column<string>(type: "text", nullable: false),
                    Feasible = table.Column<bool>(type: "boolean", nullable: false),
                    CorrectionReason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InspectionReports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InspectionReports_Inspections_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Inspections",
                        principalColumn: "PlanId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Quotes",
                columns: table => new
                {
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    Number = table.Column<int>(type: "integer", nullable: false),
                    BaseNumber = table.Column<int>(type: "integer", nullable: true),
                    ReportId = table.Column<Guid>(type: "uuid", nullable: false),
                    IssuedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    IssuedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ValidUntil = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishBy = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DurationMinutes = table.Column<int>(type: "integer", nullable: false),
                    Applicability = table.Column<string>(type: "text", nullable: false),
                    Changes = table.Column<string>(type: "text", nullable: true),
                    Currency = table.Column<string>(type: "text", nullable: false),
                    Total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Status = table.Column<string>(type: "text", nullable: false),
                    DecisionBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Decision = table.Column<string>(type: "text", nullable: true),
                    Channel = table.Column<string>(type: "text", nullable: true),
                    Evidence = table.Column<string>(type: "text", nullable: true),
                    EndedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    EndedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndReason = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Quotes", x => new { x.RequestId, x.Number });
                    table.ForeignKey(
                        name: "FK_Quotes_InspectionReports_ReportId",
                        column: x => x.ReportId,
                        principalTable: "InspectionReports",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Quotes_Quotes_RequestId_BaseNumber",
                        columns: x => new { x.RequestId, x.BaseNumber },
                        principalTable: "Quotes",
                        principalColumns: new[] { "RequestId", "Number" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Quotes_Requests_RequestId",
                        column: x => x.RequestId,
                        principalTable: "Requests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "QuoteLine",
                columns: table => new
                {
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    QuoteNumber = table.Column<int>(type: "integer", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Work = table.Column<string>(type: "text", nullable: false),
                    Materials = table.Column<string>(type: "text", nullable: false),
                    Quantity = table.Column<int>(type: "integer", nullable: false),
                    UnitPrice = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_QuoteLine", x => new { x.RequestId, x.QuoteNumber, x.Position });
                    table.ForeignKey(
                        name: "FK_QuoteLine_Quotes_RequestId_QuoteNumber",
                        columns: x => new { x.RequestId, x.QuoteNumber },
                        principalTable: "Quotes",
                        principalColumns: new[] { "RequestId", "Number" },
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    MasterId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<long>(type: "bigint", nullable: false),
                    QuoteNumber = table.Column<int>(type: "integer", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<string>(type: "text", nullable: false),
                    Result = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkRecords_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkRecords_Quotes_RequestId_QuoteNumber",
                        columns: x => new { x.RequestId, x.QuoteNumber },
                        principalTable: "Quotes",
                        principalColumns: new[] { "RequestId", "Number" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Plans_RequestId_QuoteNumber",
                table: "Plans",
                columns: new[] { "RequestId", "QuoteNumber" });

            migrationBuilder.CreateIndex(
                name: "IX_InspectionReports_PlanId_Revision",
                table: "InspectionReports",
                columns: new[] { "PlanId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Inspections_VehicleId",
                table: "Inspections",
                column: "VehicleId");

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_ReportId",
                table: "Quotes",
                column: "ReportId");

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_RequestId_BaseNumber",
                table: "Quotes",
                columns: new[] { "RequestId", "BaseNumber" });

            migrationBuilder.CreateIndex(
                name: "UX_AcceptedQuote",
                table: "Quotes",
                column: "RequestId",
                unique: true,
                filter: "\"Status\" = 'accepted'");

            migrationBuilder.CreateIndex(
                name: "UX_OfferedQuote",
                table: "Quotes",
                column: "RequestId",
                unique: true,
                filter: "\"Status\" = 'offered'");

            migrationBuilder.CreateIndex(
                name: "IX_WorkRecords_PlanId_Sequence",
                table: "WorkRecords",
                columns: new[] { "PlanId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkRecords_RequestId_QuoteNumber",
                table: "WorkRecords",
                columns: new[] { "RequestId", "QuoteNumber" });

            migrationBuilder.AddForeignKey(
                name: "FK_Plans_Quotes_RequestId_QuoteNumber",
                table: "Plans",
                columns: new[] { "RequestId", "QuoteNumber" },
                principalTable: "Quotes",
                principalColumns: new[] { "RequestId", "Number" },
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Plans_Quotes_RequestId_QuoteNumber",
                table: "Plans");

            migrationBuilder.DropTable(
                name: "QuoteLine");

            migrationBuilder.DropTable(
                name: "WorkRecords");

            migrationBuilder.DropTable(
                name: "Quotes");

            migrationBuilder.DropTable(
                name: "InspectionReports");

            migrationBuilder.DropTable(
                name: "Inspections");

            migrationBuilder.DropIndex(
                name: "IX_Plans_RequestId_QuoteNumber",
                table: "Plans");

            migrationBuilder.DropColumn(
                name: "Purpose",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "AbortReason",
                table: "Plans");

            migrationBuilder.DropColumn(
                name: "AdmittedAt",
                table: "Plans");

            migrationBuilder.DropColumn(
                name: "QuoteNumber",
                table: "Plans");

            migrationBuilder.DropColumn(
                name: "QuoteNumber",
                table: "Events");
        }
    }
}

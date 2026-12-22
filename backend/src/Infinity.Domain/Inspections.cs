namespace Infinity.Domain;

public sealed class Inspection
{
    public Guid PlanId { get; init; }
    public required Guid MasterId { get; init; }
    public required Guid VehicleId { get; init; }
    public required int VehicleVersion { get; init; }
    public required string Model { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public List<InspectionReport> Reports { get; } = [];
}

// A correction is another snapshot, so an issued quote always retains its exact basis.
public sealed class InspectionReport
{
    public int? PreservesQuoteNumber { get; init; }
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PlanId { get; init; }
    public required int Revision { get; init; }
    public required Guid AuthorId { get; init; }
    public required DateTimeOffset RecordedAt { get; init; }
    public required string Findings { get; init; }
    public required string Recommendation { get; init; }
    public required bool Feasible { get; init; }
    public string? CorrectionReason { get; init; }
}

public sealed class Quote
{
    public long RequestId { get; init; }
    public int Number { get; init; }
    public int? BaseNumber { get; init; }
    public required Guid ReportId { get; init; }
    public required Guid IssuedBy { get; init; }
    public required DateTimeOffset IssuedAt { get; init; }
    public required DateTimeOffset ValidUntil { get; init; }
    public required DateTimeOffset FinishBy { get; init; }
    public required int DurationMinutes { get; init; }
    public required string Applicability { get; init; }
    public string? Changes { get; init; }
    public required string Currency { get; init; }
    public required decimal Total { get; init; }
    public List<QuoteLine> Lines { get; init; } = [];
    public string Status { get; set; } = "offered";
    public Guid? DecisionBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? Decision { get; set; }
    public string? Channel { get; set; }
    public string? Evidence { get; set; }
    public Guid? EndedBy { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? EndReason { get; set; }

    public string StateAt(DateTimeOffset now) =>
        Status == "offered" && ValidUntil <= now ? "expired" : Status;
}

public sealed class QuoteLine
{
    public long RequestId { get; init; }
    public int QuoteNumber { get; init; }
    public int Position { get; init; }
    public required string Work { get; init; }
    public required string Materials { get; init; }
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
    public decimal Amount => Quantity * UnitPrice;
}

public sealed class WorkRecord
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public required Guid PlanId { get; init; }
    public required Guid MasterId { get; init; }
    public required long RequestId { get; init; }
    public required int QuoteNumber { get; init; }
    public required int Sequence { get; init; }
    public required DateTimeOffset At { get; init; }
    public required string Kind { get; init; }
    public string? Result { get; init; }
}

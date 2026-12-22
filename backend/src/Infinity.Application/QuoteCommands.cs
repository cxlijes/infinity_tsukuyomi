namespace Infinity.Application;

public interface IMasterCommand : IBookingCommand
{
    Guid VisitId { get; }
    int VisitVersion { get; }
}

public record StartVisit(int Version, Guid VisitId, int VisitVersion, Guid VehicleId, int VehicleVersion,
    bool VehicleChecked, bool AuthorityChecked, bool Safe, int? QuoteNumber, bool MaterialsReady) : IMasterCommand;
public record RecordInspection(int Version, Guid VisitId, int VisitVersion, string? Findings,
    string? Recommendation, bool? Feasible, Guid? Corrects, string? Reason,
    int? PreservesQuoteNumber = null) : IMasterCommand;
public record StopWork(int Version, Guid VisitId, int VisitVersion, string? Reason,
    bool ClientAgreed, bool ConsequencesSettled) : IBookingCommand;
public record ReturnStopped(int Version, Guid VisitId, int VisitVersion, string? Performed,
    bool Safe, bool RecipientChecked) : IMasterCommand;
public record AdvanceStage(int Version, Guid VisitId, int VisitVersion, int StageIndex,
    bool Confirmed) : IMasterCommand;
public record WorkControl(int Version, Guid VisitId, int VisitVersion, int QuoteNumber, string? Result,
    bool? Passed) : IMasterCommand;

public interface IQuoteChange : IRequestChange { }
public record PriceLine(string? Work, string? Materials, int Quantity, decimal? UnitPrice);
public record IssueQuote(int Version, Guid ReportId, int? BaseNumber, string? Changes, string? Applicability,
    string? Currency, PriceLine?[]? Lines, int DurationMinutes, string? FinishBy, string? ValidUntil) : IQuoteChange;
public record DecideQuote(int Version, int Number, string? Decision, string? Channel, string? Evidence,
    bool IdentityConfirmed, bool TermsConfirmed, bool ApplicabilityChecked, bool PlanConfirmed,
    Guid? HoldId = null, string? Phone = null) : IQuoteChange;
public record WithdrawQuote(int Version, int Number, string? Reason) : IQuoteChange;
public record TerminateQuote(int Version, int Number, string? Reason, bool ClientAgreed, bool Settled) : IQuoteChange;

public static class QuoteValidation
{
    public static bool Text(string? value, int length) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= length && !value.Contains('\0');

    public static bool Valid(PriceLine? line) => line != null && Text(line.Work, 300) &&
        Text(line.Materials, 300) && line.Quantity is > 0 and <= 10000 &&
        line.UnitPrice is >= 0 and <= 9999999999m && decimal.Round(line.UnitPrice.Value, 2) == line.UnitPrice;
}

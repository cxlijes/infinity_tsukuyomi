using Infinity.Domain;

namespace Infinity.Application;

public interface IRequestChange
{
    int Version { get; }
}

public record TransferRequest(int Version, Guid ManagerId, string? Reason) : IRequestChange;
public record RecordCall(int Version, string? Result, DateTimeOffset? NextContactAt,
    string? CloseAs, bool IdentityConfirmed) : IRequestChange;
public record AddNote(int Version, string? Text) : IRequestChange;
public record CloseRequest(int Version, string? Outcome, bool Confirmed, long? DuplicateOfId) : IRequestChange;

public static class RequestWorkflow
{
    public static bool IsLate(DateTimeOffset deadline, DateTimeOffset? answeredAt, DateTimeOffset now)
        => (answeredAt ?? now) > deadline;

    public static string? CheckCall(RecordCall input, DateTimeOffset now)
    {
        if (input.Result is not ("answered" or "no_answer" or "wrong_number")) return "INVALID_CALL_RESULT";
        if (input.Result == "answered" && !input.IdentityConfirmed) return "IDENTITY_REQUIRED";
        if (input.CloseAs != null)
        {
            if (input.Result != "answered" || input.NextContactAt != null ||
                input.CloseAs is not ("consultation" or "declined" or "withdrawn"))
                return "INVALID_OUTCOME";
        }
        else if (input.NextContactAt == null || input.NextContactAt <= now)
            return "NEXT_CONTACT_REQUIRED";
        return null;
    }

    public static void Finish(ContactTask task, DateTimeOffset at, bool answered)
    {
        task.Status = answered ? "completed" : "cancelled";
        task.FinishedAt = at;
        task.NextAttemptAt = null;
    }

    public static void Close(StudioRequest request, string outcome, DateTimeOffset at, long? duplicateOf = null)
    {
        request.Status = "closed";
        request.CloseOutcome = outcome;
        request.ClosedAt = at;
        request.DuplicateOfId = duplicateOf;
    }
}

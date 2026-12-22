using System.Text.Json;
using System.Text.Json.Serialization;
using System.Security.Cryptography;
using Infinity.Domain;

namespace Infinity.Application;

public record Consent(string? Revision, bool Accepted);
public record Draft(string? Intent, string? Phone, Consent? Consent,
    string? ServiceId, string[]? VariantIds, string? ProjectId,
    string? VehicleText, string? Name, string? Comment);
public record Summary([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? Service, string[] Variants);
public record Receipt(string Number, DateTimeOffset AcceptedAt, Summary Summary)
{
    public string ReplyVia => "phone";
    public object? Visit => null;

    public static Receipt From(Submission s) =>
        new($"IT-{s.RequestId:D4}", s.AcceptedAt, new(s.ServiceName, s.VariantNames));
}

public record Failure(string Code, Dictionary<string, string[]>? Errors = null);
public record Outcome(int Status, object Body);

public sealed class IntakeOptions
{
    public bool Open { get; init; }
    public string? ConsentRevision { get; init; }
    public ReplySchedule? Schedule { get; init; }
}

public interface IRequestStore
{
    Task<DateTimeOffset> Deadline(ReplySchedule schedule, DateTimeOffset accepted, CancellationToken ct);
    Task<Service[]> Catalog(CancellationToken ct);
    Task<Submission?> Find(string attempt, CancellationToken ct);
    Task<Submission?> Save(StudioRequest request, CancellationToken ct);
}

public sealed class Intake(IRequestStore store, IntakeOptions options, TimeProvider clock)
{
    public async Task<Outcome> Submit(string attempt, Draft draft, CancellationToken ct)
    {
        var hash = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(draft)));
        var previous = await store.Find(attempt, ct);
        if (previous != null) return Replay(previous, hash);

        if (!options.Open || options.Schedule is null || string.IsNullOrWhiteSpace(options.ConsentRevision))
            return new(503, new Failure("INTAKE_CLOSED"));

        var errors = new Dictionary<string, string[]>();
        var phone = PhoneNumber.Normalize(draft.Phone);
        if (phone == null) errors["phone"] = ["INVALID_PHONE"];
        if (draft.Intent is not ("consultation" or "estimate" or "visit"))
            errors["intent"] = ["INVALID_INTENT"];
        if (draft.Consent is not { Accepted: true } || draft.Consent.Revision != options.ConsentRevision)
            errors["consent"] = ["CURRENT_CONSENT_REQUIRED"];
        if (draft.ProjectId is not (null or "gle" or "g-class" or "s-class"))
            errors["projectId"] = ["UNKNOWN_PROJECT"];
        if (draft.Name?.Length > 120) errors["name"] = ["TOO_LONG"];
        if (draft.VehicleText?.Length > 200) errors["vehicleText"] = ["TOO_LONG"];
        if (draft.Comment?.Length > 3000) errors["comment"] = ["TOO_LONG"];

        var ids = draft.VariantIds ?? [];
        var service = draft.ServiceId == null ? null :
            (await store.Catalog(ct)).SingleOrDefault(s => s.Id == draft.ServiceId && s.Available);
        if (draft.ServiceId != null && service == null)
            errors["serviceId"] = ["UNAVAILABLE"];
        var variants = service?.Variants.Where(v => v.Available && ids.Contains(v.Id)).ToArray() ?? [];
        if (variants.Length != ids.Length || (ids.Length > 1 && service?.Multiple != true))
            errors["variantIds"] = ["INCOMPATIBLE_VARIANTS"];
        if (errors.Count != 0) return new(422, new Failure("VALIDATION_FAILED", errors));

        var now = DateTimeOffset.FromUnixTimeMilliseconds(clock.GetUtcNow().ToUnixTimeMilliseconds());
        var submission = new Submission
        {
            AttemptHash = attempt, PayloadHash = hash, AcceptedAt = now,
            ServiceName = service?.Name, VariantNames = variants.Select(v => v.Name).ToArray()
        };
        var customer = new Customer { Name = string.IsNullOrWhiteSpace(draft.Name) ? null : draft.Name.Trim() };
        var request = new StudioRequest
        {
            AcceptedAt = now, Intent = draft.Intent!, ConsentRevision = options.ConsentRevision,
            Phone = phone!, Customer = customer,
            Contacts = [new() { CustomerId = customer.Id, Phone = phone!, StartedAt = now }],
            ServiceId = service?.Id, VariantIds = ids, ProjectId = draft.ProjectId,
            VehicleText = draft.VehicleText?.Trim(), Comment = draft.Comment?.Trim(), Name = draft.Name?.Trim(),
            Submission = submission,
            Tasks = [new() { DueAt = await store.Deadline(options.Schedule, now, ct), CreatedAt = now }],
            Events = [new() { Kind = "web_request_accepted", OccurredAt = now, Version = 1, ResultStatus = "new" }]
        };
        var winner = await store.Save(request, ct);
        return winner == null ? new(201, Receipt.From(submission)) : Replay(winner, hash);
    }

    private static Outcome Replay(Submission previous, string hash) =>
        previous.PayloadHash == hash ? new(200, Receipt.From(previous)) :
            new(409, new Failure("IDEMPOTENCY_CONFLICT"));
}

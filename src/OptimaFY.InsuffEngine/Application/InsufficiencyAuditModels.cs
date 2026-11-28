using System.Reflection;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.InsuffEngine.Domain;

namespace OptimaFY.InsuffEngine.Application;

/// <summary>
/// What the operator has to do next, derived from the status, the plan and the clock. The worklist shows
/// it as a button, so the vocabulary is a closed set the front-end can switch on.
/// </summary>
public static class InsufficiencyNextActions
{
    /// <summary>The gap is recorded but the applicant has not been told yet.</summary>
    public const string Raise = "raise";

    /// <summary>A message attempt is due: the engine sends it (no operator click needed).</summary>
    public const string SendMessage = "send-message";

    /// <summary>A telephone attempt is due: an IMT agent has to call and record the outcome.</summary>
    public const string RecordCall = "record-call";

    /// <summary>Everything for now is sent or done; the applicant's response is awaited.</summary>
    public const string AwaitResponse = "await-response";

    /// <summary>Corrections arrived and the window is paused until they are accepted or rejected.</summary>
    public const string ReviewCorrections = "review-corrections";

    /// <summary>The window elapsed and QA owns the case (BRD §6.5).</summary>
    public const string QaReview = "qa-review";

    /// <summary>Nothing left to do: resolved, returned or fulfilment unsuccessful.</summary>
    public const string Closed = "closed";

    /// <summary>The values <see cref="For"/> can return.</summary>
    public static IReadOnlyList<string> All { get; } =
        [Raise, SendMessage, RecordCall, AwaitResponse, ReviewCorrections, QaReview, Closed];

    public static string For(Insufficiency insufficiency, InsufficiencyClock clock, DateTimeOffset now) =>
        insufficiency.Status switch
        {
            InsufficiencyStatusId.Identified => Raise,
            InsufficiencyStatusId.ResponseReceived => ReviewCorrections,
            InsufficiencyStatusId.HandedToQa => QaReview,
            InsufficiencyStatusId.Resolved
                or InsufficiencyStatusId.Returned
                or InsufficiencyStatusId.FulfilmentUnsuccessful => Closed,
            _ when clock.NextAttemptChannel == AttemptChannel.Call => RecordCall,
            _ when clock.NextAttemptChannel is { } channel && channel.IsMessage()
                && clock.NextAttemptDueAt is { } due && due <= now => SendMessage,
            _ => AwaitResponse,
        };
}

/// <summary>
/// The filters of <c>GET /api/insufficiencies/{id}/audit</c>, already parsed. The trail is append-only, so
/// the only useful knobs are the action, a time window and the page.
/// </summary>
public sealed record InsufficiencyAuditQuery
{
    /// <summary>One of <see cref="InsufficiencyAuditActions"/>; empty means every action.</summary>
    public IReadOnlyList<string>? Actions { get; init; }

    public DateTimeOffset? From { get; init; }

    public DateTimeOffset? To { get; init; }

    public int? Page { get; init; }

    /// <summary><c>null</c> = not supplied; <c>0</c> = every line (no window).</summary>
    public int? PageSize { get; init; }

    public bool All { get; init; }
}

/// <summary>Query-string contract of the audit endpoint; same parsing rules as the worklist.</summary>
public static class InsufficiencyAuditRequest
{
    private static readonly string[] KnownActions = typeof(InsufficiencyAuditActions)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(field => field.IsLiteral && field.FieldType == typeof(string))
        .Select(field => (string)field.GetRawConstantValue()!)
        .ToArray();

    /// <summary>Every action name the trail can contain, sorted for stable messages.</summary>
    public static IReadOnlyList<string> Actions => KnownActions.OrderBy(action => action).ToArray();

    public static (InsufficiencyAuditQuery Query, IReadOnlyDictionary<string, string[]> Errors) Bind(
        string[]? action,
        DateTimeOffset? from,
        DateTimeOffset? to,
        int? page,
        int? pageSize,
        bool? all)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var tokens = action is null
            ? []
            : action
                .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(token => token.Length > 0)
                .Select(token => token.ToLowerInvariant())
                .ToArray();

        var invalid = tokens.Where(token => !KnownActions.Contains(token, StringComparer.Ordinal)).ToArray();

        if (invalid.Length > 0)
        {
            errors["action"] =
            [
                $"'{string.Join("', '", invalid)}' is not an audit action. Allowed: {string.Join(", ", Actions)}.",
            ];
        }

        if (from is { } lower && to is { } upper && lower > upper)
        {
            errors["from"] = ["from must be at or before to."];
        }

        if (page is < 1)
        {
            errors["page"] = ["page must be 1 or greater."];
        }

        if (pageSize is < 0)
        {
            errors["pageSize"] = ["pageSize must be 0 (all lines) or a positive number."];
        }

        var query = new InsufficiencyAuditQuery
        {
            Actions = tokens.Length == 0 || invalid.Length > 0 ? null : tokens.Distinct().ToArray(),
            From = from,
            To = to,
            Page = page,
            PageSize = pageSize,
            All = all == true,
        };

        return (query, errors);
    }
}

/// <summary>One line of the audit trail as the API exposes it.</summary>
public sealed record InsufficiencyAuditEntryResponse(
    Guid Id,
    Guid InsufficiencyId,
    Guid CaseId,
    string Action,
    InsufficiencyStatusId? FromStatus,
    InsufficiencyStatusId? ToStatus,
    string Actor,
    DateTimeOffset OccurredAt,
    int? AttemptNumber,
    Guid? EvidenceId,
    string? Note)
{
    public static InsufficiencyAuditEntryResponse From(InsufficiencyAuditEntry entry) => new(
        entry.Id,
        entry.InsufficiencyId,
        entry.CaseId,
        entry.Action,
        entry.FromStatus,
        entry.ToStatus,
        entry.Actor,
        entry.OccurredAt,
        entry.AttemptNumber,
        entry.EvidenceId,
        entry.Note);
}

/// <summary>
/// A page of the trail, oldest line first (the order a reviewer reads it in). <see cref="Truncated"/> is
/// <c>true</c> when more lines match than this response carries.
/// </summary>
public sealed record InsufficiencyAuditTrailResponse(
    Guid InsufficiencyId,
    Guid CaseId,
    int TotalCount,
    int Page,
    int PageSize,
    int TotalPages,
    bool HasMore,
    bool Unpaged,
    bool Truncated,
    IReadOnlyList<InsufficiencyAuditEntryResponse> Entries);

/// <summary>
/// The 360 view of one insufficiency: the aggregate (status, clock, contact, assignment, mark, attempts),
/// what the operator should do next, and the head of the audit trail.
/// </summary>
public sealed record InsufficiencyDetailResponse(
    InsufficiencyResponse Insufficiency,
    string NextAction,
    InsufficiencyAuditTrailResponse Audit);

using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;
using OptimaFY.InsuffEngine.Domain;

namespace OptimaFY.InsuffEngine.Application;

/// <summary>Sort keys the worklist understands.</summary>
public enum InsufficiencySortField
{
    /// <summary>Oldest/newest raised first (the default: <c>raisedAt</c>, descending).</summary>
    RaisedAt,

    /// <summary>The clock deadline (<c>dueDate</c>); the urgency order of the IMT queue.</summary>
    DueDate,

    /// <summary>Derived remaining working days (<c>remainingDays</c>); ascending puts urgent rows on top.</summary>
    RemainingDays,

    /// <summary>Reference number, the key a supervisor searches by.</summary>
    ReferenceNumber,

    /// <summary>Lifecycle status.</summary>
    Status,

    /// <summary>Last time the sweep scored the clock.</summary>
    LastEvaluatedAt,
}

/// <summary>
/// Everything a grid needs to filter on, already parsed. The endpoint builds it from the query string
/// through <see cref="InsufficiencyListRequest.Bind"/>; the workbench service only sees typed values.
/// </summary>
public sealed record InsufficiencyListQuery
{
    public Guid? CaseId { get; init; }

    public string? CustomerId { get; init; }

    public string? ReferenceNumber { get; init; }

    public IReadOnlyList<InsufficiencyStatusId>? Statuses { get; init; }

    public IReadOnlyList<SlaBand>? Bands { get; init; }

    public IReadOnlyList<InsufficiencyType>? Types { get; init; }

    public IReadOnlyList<InsufficiencyMark>? Marks { get; init; }

    /// <summary>The <em>next</em> planned attempt channel, i.e. what has to happen next.</summary>
    public IReadOnlyList<AttemptChannel>? Channels { get; init; }

    public string? AssignedTo { get; init; }

    public bool? Unassigned { get; init; }

    public bool? Open { get; init; }

    public DateOnly? RaisedFrom { get; init; }

    public DateOnly? RaisedTo { get; init; }

    public DateOnly? DueFrom { get; init; }

    public DateOnly? DueTo { get; init; }

    public InsufficiencySortField Sort { get; init; } = InsufficiencySortField.RaisedAt;

    public bool Descending { get; init; } = true;

    public int? Page { get; init; }

    /// <summary><c>null</c> = not supplied (the configured default applies); <c>0</c> = unpaged.</summary>
    public int? PageSize { get; init; }

    /// <summary><c>all=true</c> is the readable alias of <c>pageSize=0</c>.</summary>
    public bool All { get; init; }
}

/// <summary>
/// Query-string contract of <c>GET /api/insufficiencies/</c>. Parsing lives here (not in the endpoint)
/// so the same rules are unit-testable and every rejection is a 400 with a field-level error.
/// </summary>
public static class InsufficiencyListRequest
{
    private static readonly Dictionary<string, InsufficiencySortField> SortNamesLookup =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["raisedAt"] = InsufficiencySortField.RaisedAt,
            ["dueDate"] = InsufficiencySortField.DueDate,
            ["remainingDays"] = InsufficiencySortField.RemainingDays,
            ["referenceNumber"] = InsufficiencySortField.ReferenceNumber,
            ["status"] = InsufficiencySortField.Status,
            ["lastEvaluatedAt"] = InsufficiencySortField.LastEvaluatedAt,
        };

    /// <summary>The accepted values of <c>?sort=</c>.</summary>
    public static IReadOnlyList<string> SortNames => SortNamesLookup.Keys.ToArray();

    public static (InsufficiencyListQuery Query, IReadOnlyDictionary<string, string[]> Errors) Bind(
        Guid? caseId,
        string? customerId,
        string? referenceNumber,
        string[]? status,
        string[]? band,
        string[]? type,
        string[]? mark,
        string[]? channel,
        string? assignedTo,
        bool? unassigned,
        bool? open,
        DateOnly? raisedFrom,
        DateOnly? raisedTo,
        DateOnly? dueFrom,
        DateOnly? dueTo,
        string? sort,
        string? order,
        int? page,
        int? pageSize,
        bool? all)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var sortField = InsufficiencySortField.RaisedAt;
        var descending = true;

        if (!string.IsNullOrWhiteSpace(sort) && !SortNamesLookup.TryGetValue(sort.Trim(), out sortField))
        {
            errors["sort"] = [$"'{sort}' is not a sort key. Allowed: {string.Join(", ", SortNamesLookup.Keys)}."];
            sortField = InsufficiencySortField.RaisedAt;
        }

        if (!string.IsNullOrWhiteSpace(order))
        {
            descending = order.Trim().ToLowerInvariant() switch
            {
                "asc" or "ascending" => false,
                "desc" or "descending" => true,
                _ => true,
            };

            if (order.Trim().ToLowerInvariant() is not ("asc" or "ascending" or "desc" or "descending"))
            {
                errors["order"] = [$"'{order}' is not an order. Allowed: asc, desc."];
            }
        }

        if (page is < 1)
        {
            errors["page"] = ["page must be 1 or greater."];
        }

        if (pageSize is < 0)
        {
            errors["pageSize"] = ["pageSize must be 0 (all rows) or a positive number."];
        }

        if (unassigned == true && !string.IsNullOrWhiteSpace(assignedTo))
        {
            errors["unassigned"] = ["Send either assignedTo or unassigned, not both."];
        }

        if (raisedFrom is { } rf && raisedTo is { } rt && rf > rt)
        {
            errors["raisedFrom"] = ["raisedFrom must be on or before raisedTo."];
        }

        if (dueFrom is { } df && dueTo is { } dt && df > dt)
        {
            errors["dueFrom"] = ["dueFrom must be on or before dueTo."];
        }

        var query = new InsufficiencyListQuery
        {
            CaseId = caseId,
            CustomerId = Trimmed(customerId),
            ReferenceNumber = Trimmed(referenceNumber),
            Statuses = EnumList<InsufficiencyStatusId>(status, "status", errors),
            Bands = EnumList<SlaBand>(band, "band", errors),
            Types = EnumList<InsufficiencyType>(type, "type", errors),
            Marks = EnumList<InsufficiencyMark>(mark, "mark", errors),
            Channels = EnumList<AttemptChannel>(channel, "channel", errors),
            AssignedTo = Trimmed(assignedTo),
            Unassigned = unassigned,
            Open = open,
            RaisedFrom = raisedFrom,
            RaisedTo = raisedTo,
            DueFrom = dueFrom,
            DueTo = dueTo,
            Sort = sortField,
            Descending = descending,
            Page = page,
            PageSize = pageSize,
            All = all == true,
        };

        return (query, errors);
    }

    /// <summary>Accepts repeated keys (<c>?status=A&amp;status=B</c>) and comma lists (<c>?status=A,B</c>).</summary>
    private static IReadOnlyList<string> Tokens(string[]? values) =>
        values is null
            ? []
            : values
                .SelectMany(value => value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                .Where(token => token.Length > 0)
                .ToArray();

    private static IReadOnlyList<T>? EnumList<T>(
        string[]? values,
        string field,
        Dictionary<string, string[]> errors) where T : struct, Enum
    {
        var tokens = Tokens(values);

        if (tokens.Count == 0)
        {
            return null;
        }

        var parsed = new List<T>();
        var invalid = new List<string>();

        foreach (var token in tokens)
        {
            if (Enum.TryParse<T>(token, ignoreCase: true, out var value) && Enum.IsDefined(value))
            {
                parsed.Add(value);
            }
            else
            {
                invalid.Add(token);
            }
        }

        if (invalid.Count > 0)
        {
            errors[field] =
            [
                $"'{string.Join("', '", invalid)}' is not a valid {field}. Allowed: {string.Join(", ", Enum.GetNames<T>())}.",
            ];
        }

        return parsed.Count == 0 ? null : parsed.Distinct().ToArray();
    }

    private static string? Trimmed(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// One row of the worklist grid: identity, lifecycle, the live clock, what happens next and who owns it.
/// Contact details are deliberately absent — the row is a triage view, the 360 payload carries the PII.
/// </summary>
public sealed record InsufficiencyListItemResponse(
    Guid Id,
    Guid CaseId,
    string ReferenceNumber,
    string? CustomerId,
    string? ApplicantName,
    InsufficiencyType Type,
    string Reason,
    InsufficiencyStatusId Status,
    bool IsOpen,
    string SlaProfileName,
    bool UsesDefaultProfile,
    SlaBand Band,
    SlaClockState ClockState,
    double ElapsedWorkingDays,
    double RemainingWorkingDays,
    double PercentUsed,
    bool WindowExpired,
    DateTimeOffset RaisedAt,
    DateTimeOffset WindowEndsAt,
    DateTimeOffset? ResolvedAt,
    DateTimeOffset LastEvaluatedAt,
    int AttemptCount,
    int AttemptsRemaining,
    int? NextAttemptNumber,
    AttemptChannel? NextAttemptChannel,
    DateTimeOffset? NextAttemptDueAt,
    int EvidenceCount,
    string? AssignedTo,
    DateTimeOffset? AssignedAt,
    InsufficiencyMark Mark,
    string? MarkNote,
    DateTimeOffset? MarkedAt,
    string? MarkedBy)
{
    public static InsufficiencyListItemResponse From(
        Insufficiency insufficiency,
        DateTimeOffset now,
        IWorkingDayCalendar calendar)
    {
        var clock = insufficiency.ReadClock(now, calendar);

        return new InsufficiencyListItemResponse(
            insufficiency.Id,
            insufficiency.CaseId,
            insufficiency.ReferenceNumber,
            insufficiency.CustomerId,
            insufficiency.ApplicantName,
            insufficiency.Type,
            insufficiency.Reason,
            insufficiency.Status,
            insufficiency.IsOpen,
            insufficiency.SlaProfileName,
            insufficiency.IsDefaultProfile,
            clock.Band,
            clock.State,
            clock.ElapsedWorkingDays,
            clock.RemainingWorkingDays,
            clock.PercentUsed,
            clock.Expired,
            insufficiency.RaisedAt,
            insufficiency.WindowEndsAt,
            insufficiency.ResolvedAt,
            insufficiency.LastEvaluatedAt,
            insufficiency.AttemptCount,
            clock.AttemptsRemaining,
            clock.NextAttemptNumber,
            clock.NextAttemptChannel,
            clock.NextAttemptDueAt,
            clock.EvidenceCount,
            insufficiency.AssignedTo,
            insufficiency.AssignedAt,
            insufficiency.Mark,
            insufficiency.MarkNote,
            insufficiency.MarkedAt,
            insufficiency.MarkedBy);
    }
}

/// <summary>Dashboard chips: the same filters, counted. Always covers the whole evaluated set, not one page.</summary>
public sealed record InsufficiencyListTotalsResponse(
    int Total,
    int Open,
    int Expired,
    int Unassigned,
    int Marked,
    IReadOnlyDictionary<string, int> ByBand,
    IReadOnlyDictionary<string, int> ByStatus);

/// <summary>
/// The worklist page. <see cref="Truncated"/> is the flag the UI needs: <c>true</c> means more rows matched
/// than the engine evaluates in one call, so the counts and pages describe the evaluated subset.
/// </summary>
public sealed record InsufficiencyListResponse(
    IReadOnlyList<InsufficiencyListItemResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    bool HasMore,
    bool Unpaged,
    bool Truncated,
    InsufficiencyListTotalsResponse Totals);

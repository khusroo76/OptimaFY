using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>Actions recorded in the applicant's ALCOA+ activity log.</summary>
public static class ApplicantActivityActions
{
    public const string DocumentUploaded = "document.uploaded";
    public const string DraftSaved = "draft.saved";
    public const string DraftValidated = "draft.validated";
    public const string AcknowledgmentGenerated = "acknowledgment.generated";
    public const string LoaSigned = "loa.signed";
    public const string PaymentRecorded = "payment.recorded";
    public const string PaymentRejected = "payment.rejected";
    public const string CaseCreated = "case.created";
    public const string InsufficiencyDocumentUploaded = "insufficiency.document-uploaded";
    public const string DraftReminderSent = "draft.reminder-sent";
}

public sealed record ApplicantActivityResponse(
    Guid Id,
    long Sequence,
    string Action,
    string EntityType,
    string EntityId,
    string? ApplicationNumber,
    string? CaseReference,
    string Summary,
    string? DetailsJson,
    string Actor,
    DateTimeOffset OccurredAt,
    string? CorrelationId,
    string PreviousHash,
    string Hash)
{
    public static ApplicantActivityResponse From(ApplicantActivity activity) => new(
        activity.Id,
        activity.Sequence,
        activity.Action,
        activity.EntityType,
        activity.EntityId,
        activity.ApplicationNumber,
        activity.CaseReference,
        activity.Summary,
        activity.DetailsJson,
        activity.Actor,
        activity.OccurredAt,
        activity.CorrelationId,
        activity.PreviousHash,
        activity.Hash);
}

public sealed record ApplicantActivityPage(
    IReadOnlyList<ApplicantActivityResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    bool ChainValid,
    string? ChainBrokenAtSequence = null);

/// <summary>
/// The append-only applicant activity log. Every row carries the ALCOA+ attributes (attributable actor,
/// server UTC timestamp, contemporaneous write, original content, accurate summary) plus a per-applicant
/// sequence and hash chain. There is deliberately no update or delete path.
/// </summary>
public sealed class ApplicantActivities
{
    private readonly OptimumCoreDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly ISystemClock _clock;

    public ApplicantActivities(
        OptimumCoreDbContext db,
        ICurrentUser currentUser,
        ISystemClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    /// <summary>
    /// Appends one activity in the caller's unit of work. The caller saves; nothing here commits, so the
    /// activity lands in the same transaction as the change it describes.
    /// </summary>
    public async Task<ApplicantActivity> AppendAsync(
        Guid applicantId,
        string action,
        string entityType,
        string entityId,
        string? applicationNumber,
        string? caseReference,
        string summary,
        string? detailsJson = null,
        CancellationToken cancellationToken = default)
    {
        // Several activities may be appended in one unit of work before SaveChanges: the pending rows in
        // this context are part of the chain, not invisible to the database read.
        var pending = _db.ChangeTracker.Entries<ApplicantActivity>()
            .Where(entry => entry.State == EntityState.Added && entry.Entity.ApplicantId == applicantId)
            .Select(entry => entry.Entity)
            .OrderByDescending(activity => activity.Sequence)
            .FirstOrDefault();

        var last = pending ?? await _db.ApplicantActivities
            .AsNoTracking()
            .Where(activity => activity.ApplicantId == applicantId)
            .OrderByDescending(activity => activity.Sequence)
            .FirstOrDefaultAsync(cancellationToken);

        var actor = string.IsNullOrWhiteSpace(_currentUser.SubjectName)
            ? applicantId.ToString("D")
            : _currentUser.SubjectName;

        var activity = ApplicantActivity.Append(
            applicantId,
            (last?.Sequence ?? 0) + 1,
            action,
            entityType,
            entityId,
            applicationNumber,
            caseReference,
            summary,
            detailsJson,
            actor,
            Activity.Current?.Id,
            last?.Hash ?? string.Empty,
            _clock.UtcNow);

        _db.ApplicantActivities.Add(activity);

        return activity;
    }

    public async Task<ApplicantActivityPage> ListAsync(
        Guid applicantId,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        page = page < 1 ? 1 : page;
        pageSize = pageSize is < 1 or > 200 ? 50 : pageSize;

        var query = _db.ApplicantActivities
            .AsNoTracking()
            .Where(activity => activity.ApplicantId == applicantId);

        var total = await query.CountAsync(cancellationToken);

        var all = await query
            .OrderBy(activity => activity.Sequence)
            .ToArrayAsync(cancellationToken);

        var rows = all.Skip((page - 1) * pageSize).Take(pageSize).ToArray();

        var (valid, brokenAt) = VerifyChain(all);

        return new ApplicantActivityPage(
            rows.Select(ApplicantActivityResponse.From).ToArray(),
            page,
            pageSize,
            total,
            valid,
            brokenAt);
    }

    /// <summary>Recomputes every row's hash and checks the sequence and previous-hash links.</summary>
    public static (bool Valid, string? BrokenAtSequence) VerifyChain(IEnumerable<ApplicantActivity> activities)
    {
        var previous = string.Empty;
        long expectedSequence = 1;

        foreach (var activity in activities.OrderBy(item => item.Sequence))
        {
            if (activity.Sequence != expectedSequence
                || !string.Equals(activity.PreviousHash, previous, StringComparison.Ordinal)
                || !string.Equals(ApplicantActivity.ComputeHash(activity), activity.Hash, StringComparison.Ordinal))
            {
                return (false, activity.Sequence.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }

            previous = activity.Hash;
            expectedSequence++;
        }

        return (true, null);
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Applicants;
using OptimaFY.OptimumCore.Application.Intake;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>One document the corporate user attaches to a check: the same shape the applicant intake accepts.</summary>
public sealed record CorporateCaseDocumentRequest(
    string? CheckCode,
    string? FileName,
    string? ContentType,
    string? ContentBase64,
    Dictionary<string, JsonElement>? Values = null);

/// <summary>
/// A B2B case submission (roadmap item 19, slice 5): the corporate user submits on behalf of a person - the
/// applicant - under the corporate's client, and the case carries who submitted it.
/// </summary>
public sealed record CorporateCaseSubmitRequest(
    string? ApplicantName = null,
    string? ApplicantEmail = null,
    string? ApplicantPhone = null,
    string? SubjectName = null,
    string? PackageCode = null,
    IReadOnlyList<string>? SelectedOptionalChecks = null,
    IReadOnlyList<CorporateCaseDocumentRequest>? Documents = null);

public sealed record CorporateCaseCreatedResponse(
    Guid CaseId,
    string ReferenceNumber,
    string ClientCode,
    string ApplicantId,
    string ApplicantName,
    string ApplicantEmail,
    string? PackageCode,
    string Stage,
    string Status,
    string PortalStatus,
    DateTimeOffset SubmittedAt,
    Guid SubmittedByUserId,
    string SubmittedByUserName);

/// <summary>One row of the corporate case dashboard and of the IMS Applications tab.</summary>
public sealed record CorporateCaseRowResponse(
    Guid CaseId,
    string ReferenceNumber,
    string? ClientCode,
    string? ClientName,
    string ApplicantName,
    string? PackageCode,
    string Stage,
    string Status,
    string PortalStatus,
    string? SubmittedByUserId,
    string? SubmittedByUserName,
    DateTimeOffset SubmittedAt,
    DateTimeOffset LastTransitionAt,
    DateTimeOffset? ClosedAt,
    bool IsOpen);

/// <summary>The four cards above the corporate case table: total, pending, in progress and closed.</summary>
public sealed record CorporateCaseCardsResponse(int Total, int Pending, int InProgress, int Closed);

public sealed record CorporateCaseListResponse(
    CorporateCaseCardsResponse Cards,
    IReadOnlyList<CorporateCaseRowResponse> Rows,
    int TotalCount,
    int Page,
    int PageSize);

/// <summary>The dashboard filters: a status bucket, a keyword and a submitted-date window, then paging.</summary>
public sealed record CorporateCaseQuery(
    string? Status = null,
    string? Keyword = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    int Page = 1,
    int PageSize = 25);

/// <summary>
/// The corporate's cases (roadmap item 19, slice 5): the B2B submission itself - which creates (or finds) the
/// applicant row under the corporate's client and sends the intake to CaseEngine with the submitter stamped
/// on it - and the dashboard reads shared with the IMS Applications tab. A corporate user sees every row only
/// with <c>view_all_cases</c>; otherwise only the cases they submitted themselves.
/// </summary>
public sealed class CorporateCases
{
    private readonly OptimumCoreDbContext _db;
    private readonly CorporateGate _gate;
    private readonly IApplicantCaseGateway _cases;
    private readonly ICorporateCaseGateway _corporateCases;
    private readonly IntakeResolver _intakes;
    private readonly ApplicantActivities _activities;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;

    public CorporateCases(
        OptimumCoreDbContext db,
        CorporateGate gate,
        IApplicantCaseGateway cases,
        ICorporateCaseGateway corporateCases,
        IntakeResolver intakes,
        ApplicantActivities activities,
        UserAuditLog audit,
        ISystemClock clock)
    {
        _db = db;
        _gate = gate;
        _cases = cases;
        _corporateCases = corporateCases;
        _intakes = intakes;
        _activities = activities;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>
    /// Submits a B2B case on behalf of an applicant. The gate needs <c>create_case</c> and an Active
    /// corporate; the corporate must be bound to a client (its packages are the client's). The applicant row
    /// is created once per client and mailbox, so the person keeps the case and can be given a password later.
    /// </summary>
    public async Task<Result<CorporateCaseCreatedResponse>> SubmitAsync(
        Guid proId,
        CorporateCaseSubmitRequest request,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, CorporatePermission.CreateCase, cancellationToken);

        if (gate.IsFailure)
        {
            return Result<CorporateCaseCreatedResponse>.Fail(gate.Error!);
        }

        var (user, corporate) = gate.Value;

        if (corporate.ClientId is not { } clientId)
        {
            return Result<CorporateCaseCreatedResponse>.Fail(
                ErrorCodes.CorporateClientMissing,
                "The corporate is not bound to a client yet, so it has no packages to submit against.");
        }

        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.ApplicantName))
        {
            errors["applicantName"] = ["The applicant's full name is required."];
        }

        if (!IsEmail(request.ApplicantEmail))
        {
            errors["applicantEmail"] = ["A valid applicant email address is required."];
        }

        if (string.IsNullOrWhiteSpace(request.PackageCode))
        {
            errors["packageCode"] = ["A package code is required."];
        }

        if (errors.Count > 0)
        {
            return Result<CorporateCaseCreatedResponse>.Fail(AppError.Validation(errors));
        }

        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == clientId, cancellationToken);

        if (client is null || !client.IsActive)
        {
            return Result<CorporateCaseCreatedResponse>.Fail(
                ErrorCodes.ClientNotFound, "The corporate's client is not active.");
        }

        var packageCode = request.PackageCode!.Trim();
        var selectedOptional = request.SelectedOptionalChecks?
            .Where(code => !string.IsNullOrWhiteSpace(code))
            .Select(code => code.Trim())
            .ToArray() ?? [];

        var resolved = await _intakes.ResolveAsync(
            new IntakeResolveRequest(client.ClientCode, packageCode, null, selectedOptional, null, null),
            cancellationToken);

        if (resolved.IsFailure)
        {
            return Result<CorporateCaseCreatedResponse>.Fail(resolved.Error!);
        }

        var resolution = resolved.Value;
        var now = _clock.UtcNow;
        var email = Applicant.NormaliseEmail(request.ApplicantEmail);
        var fullName = request.ApplicantName!.Trim();
        var externalId = Applicant.ComposeExternalId(client.ClientCode, email);

        var applicant = await _db.Applicants
            .FirstOrDefaultAsync(row => row.ExternalId == externalId, cancellationToken);

        if (applicant is not null && !applicant.IsActive)
        {
            return Result<CorporateCaseCreatedResponse>.Fail(
                ErrorCodes.ApplicantInactive, "This applicant account is deactivated.");
        }

        var isNewApplicant = applicant is null;

        applicant ??= Applicant.RegisterOnBehalf(
            client.ClientCode, email, fullName, request.ApplicantPhone, now);

        var documents = (request.Documents ?? [])
            .Select(document => new ApplicantIntakeDocument(
                (document.CheckCode ?? string.Empty).Trim(),
                (document.FileName ?? string.Empty).Trim(),
                (document.ContentType ?? "application/octet-stream").Trim(),
                document.ContentBase64 ?? string.Empty,
                document.Values))
            .ToArray();

        var created = await _cases.SubmitIntakeAsync(
            new ApplicantIntakeRequest(
                applicant.Id.ToString("D"),
                fullName,
                email,
                client.ClientCode,
                string.IsNullOrWhiteSpace(request.SubjectName) ? null : request.SubjectName.Trim(),
                string.IsNullOrWhiteSpace(request.ApplicantPhone) ? null : request.ApplicantPhone.Trim(),
                resolution.PackageCode ?? packageCode,
                selectedOptional,
                documents,
                corporate.Id,
                user.Id.ToString("D"),
                user.FullName),
            cancellationToken);

        if (created.IsFailure)
        {
            return Result<CorporateCaseCreatedResponse>.Fail(created.Error!);
        }

        if (isNewApplicant)
        {
            _db.Applicants.Add(applicant);
        }

        await _activities.AppendAsync(
            applicant.Id,
            ApplicantActivityActions.CaseCreated,
            "Case",
            created.Value.CaseId.ToString("D"),
            applicationNumber: null,
            created.Value.ReferenceNumber,
            $"Case {created.Value.ReferenceNumber} submitted by {user.FullName} on the applicant's behalf.",
            cancellationToken: cancellationToken);

        _audit.Record(
            UserAuditActions.CorporateCaseSubmitted,
            AuditEntityTypes.Corporate,
            corporate.Id,
            $"Case {created.Value.ReferenceNumber} submitted for {email} by {user.FullName}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateCaseCreatedResponse>.Ok(new CorporateCaseCreatedResponse(
            created.Value.CaseId,
            created.Value.ReferenceNumber,
            client.ClientCode,
            applicant.Id.ToString("D"),
            fullName,
            email,
            created.Value.PackageCode ?? resolution.PackageCode ?? packageCode,
            created.Value.Stage,
            created.Value.Status,
            created.Value.PortalStatus,
            created.Value.SubmittedAt,
            user.Id,
            user.FullName));
    }

    private static bool IsEmail(string? email)
    {
        var trimmed = (email ?? string.Empty).Trim();

        if (trimmed.Length is < 3 or > 320 || trimmed.Contains(' ', StringComparison.Ordinal))
        {
            return false;
        }

        var at = trimmed.IndexOf('@', StringComparison.Ordinal);

        return at > 0 && at < trimmed.Length - 1 && trimmed.IndexOf('@', at + 1) < 0;
    }

    /// <summary>
    /// The corporate's case dashboard: the four cards, the filtered rows and the paging. A user with
    /// <c>view_all_cases</c> sees every case of the corporate; anyone else only the ones they submitted.
    /// </summary>
    public async Task<Result<CorporateCaseListResponse>> ListAsync(
        Guid proId,
        CorporateCaseQuery query,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, cancellationToken: cancellationToken);

        if (gate.IsFailure)
        {
            return Result<CorporateCaseListResponse>.Fail(gate.Error!);
        }

        var (user, corporate) = gate.Value;
        var onlySubmittedBy = user.HasPermission(CorporatePermission.ViewAllCases)
            ? null
            : user.Id.ToString("D");

        return await ComposeAsync(corporate, query, onlySubmittedBy, cancellationToken);
    }

    /// <summary>
    /// One case of the corporate by reference. A reference the corporate did not submit answers 404, never
    /// 403; a user without <c>view_all_cases</c> may only open a case they submitted themselves.
    /// </summary>
    public async Task<Result<ApplicantCaseDetail>> GetAsync(
        Guid proId,
        string referenceNumber,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, cancellationToken: cancellationToken);

        if (gate.IsFailure)
        {
            return Result<ApplicantCaseDetail>.Fail(gate.Error!);
        }

        var (user, corporate) = gate.Value;

        if (string.IsNullOrWhiteSpace(referenceNumber))
        {
            return Result<ApplicantCaseDetail>.Fail(
                AppError.Validation("referenceNumber", "A case reference number is required."));
        }

        var detail = await _corporateCases.GetCaseAsync(
            corporate.Id, referenceNumber.Trim(), cancellationToken);

        if (detail.IsFailure)
        {
            return detail;
        }

        if (!user.HasPermission(CorporatePermission.ViewAllCases))
        {
            var rows = await _corporateCases.GetAsync(corporate.Id, cancellationToken);

            if (rows.IsFailure)
            {
                return Result<ApplicantCaseDetail>.Fail(rows.Error!);
            }

            var submittedByMe = rows.Value.Cases.Any(item =>
                string.Equals(item.ReferenceNumber, referenceNumber.Trim(), StringComparison.OrdinalIgnoreCase)
                && item.SubmittedByUserId == user.Id.ToString("D"));

            if (!submittedByMe)
            {
                return Result<ApplicantCaseDetail>.Fail(
                    ErrorCodes.NotFound, $"Case '{referenceNumber}' does not exist.");
            }
        }

        return detail;
    }

    /// <summary>The IMS corporate Applications tab: every case of one corporate, no user scoping.</summary>
    public async Task<Result<CorporateCaseListResponse>> ListForImsAsync(
        Guid corporateId,
        CorporateCaseQuery query,
        CancellationToken cancellationToken = default)
    {
        var corporate = await _db.Corporates.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == corporateId, cancellationToken);

        if (corporate is null)
        {
            return Result<CorporateCaseListResponse>.Fail(
                ErrorCodes.CorporateNotFound, "No such corporate.");
        }

        return await ComposeAsync(corporate, query, null, cancellationToken);
    }

    /// <summary>The IMS corporate Applications tab's stat cards, without the rows.</summary>
    public async Task<Result<CorporateCaseCardsResponse>> SummaryForImsAsync(
        Guid corporateId,
        CancellationToken cancellationToken = default)
    {
        var list = await ListForImsAsync(
            corporateId, new CorporateCaseQuery(null, null, null, null, 1, 1), cancellationToken);

        return list.IsFailure
            ? Result<CorporateCaseCardsResponse>.Fail(list.Error!)
            : Result<CorporateCaseCardsResponse>.Ok(list.Value.Cards);
    }

    private async Task<Result<CorporateCaseListResponse>> ComposeAsync(
        Corporate corporate,
        CorporateCaseQuery query,
        string? onlySubmittedByUserId,
        CancellationToken cancellationToken)
    {
        var bucket = BucketOfStatus(query.Status);

        if (bucket is null && !string.IsNullOrWhiteSpace(query.Status)
            && !string.Equals(query.Status.Trim(), "all", StringComparison.OrdinalIgnoreCase))
        {
            return Result<CorporateCaseListResponse>.Fail(AppError.Validation(
                "status", "Status must be pending, in_progress or closed."));
        }

        var payload = await _corporateCases.GetAsync(corporate.Id, cancellationToken);

        if (payload.IsFailure)
        {
            return Result<CorporateCaseListResponse>.Fail(payload.Error!);
        }

        string? clientName = null;

        if (corporate.ClientId is { } clientId)
        {
            clientName = await _db.Clients.AsNoTracking()
                .Where(client => client.Id == clientId)
                .Select(client => client.ClientNameEn)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var scoped = (onlySubmittedByUserId is null
                ? payload.Value.Cases
                : payload.Value.Cases.Where(item => item.SubmittedByUserId == onlySubmittedByUserId))
            .ToArray();

        var cards = new CorporateCaseCardsResponse(
            scoped.Length,
            scoped.Count(item => BucketOfStage(item.Stage) == PendingBucket),
            scoped.Count(item => BucketOfStage(item.Stage) == InProgressBucket),
            scoped.Count(item => BucketOfStage(item.Stage) == ClosedBucket));

        IEnumerable<CorporateCaseSummary> filtered = scoped;

        if (bucket is not null)
        {
            filtered = filtered.Where(item => BucketOfStage(item.Stage) == bucket);
        }

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var keyword = query.Keyword.Trim();
            filtered = filtered.Where(item =>
                item.ReferenceNumber.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                || (item.ClientCode?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
                || (item.PackageCode?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
                || (item.SubmittedByUserName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        if (query.From is { } from)
        {
            filtered = filtered.Where(item => item.SubmittedAt >= from);
        }

        if (query.To is { } to)
        {
            filtered = filtered.Where(item => item.SubmittedAt <= to);
        }

        var matched = filtered.ToArray();
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize is < 1 or > 200 ? 25 : query.PageSize;

        var rows = matched
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(item => new CorporateCaseRowResponse(
                item.CaseId,
                item.ReferenceNumber,
                item.ClientCode,
                clientName,
                item.ApplicantName ?? item.ReferenceNumber,
                item.PackageCode,
                item.Stage,
                item.Status,
                item.PortalStatus,
                item.SubmittedByUserId,
                item.SubmittedByUserName,
                item.SubmittedAt,
                item.LastTransitionAt,
                item.ClosedAt,
                BucketOfStage(item.Stage) != ClosedBucket))
            .ToArray();

        return Result<CorporateCaseListResponse>.Ok(new CorporateCaseListResponse(
            cards, rows, matched.Length, page, pageSize));
    }

    private const string PendingBucket = "pending";
    private const string InProgressBucket = "in_progress";
    private const string ClosedBucket = "closed";

    /// <summary>Maps a stage onto the three buckets the cards and the status filter speak.</summary>
    private static string BucketOfStage(string? stage) => (stage ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "submitted" => PendingBucket,
        "finalised" or "finalized" or "handedtoqa" or "cancelled" or "canceled" => ClosedBucket,
        _ => InProgressBucket,
    };

    private static string? BucketOfStatus(string? status) =>
        string.IsNullOrWhiteSpace(status)
            ? null
            : status.Trim().ToLowerInvariant() switch
            {
                PendingBucket => PendingBucket,
                InProgressBucket => InProgressBucket,
                ClosedBucket => ClosedBucket,
                _ => null,
            };
}

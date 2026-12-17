using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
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
    /// Submits a B2B case on behalf of an applicant and charges it under the corporate's payment method
    /// (roadmap item 19, slices 5-6): <c>wallet_top_up</c> debits the wallet at once, <c>monthly_invoice</c>
    /// records an unbilled charge, and <c>pay_on_submit</c> holds the submission until its payment reference
    /// is recorded - nothing reaches CaseEngine while it is held.
    /// </summary>
    public async Task<Result<CorporateCaseSubmissionResponse>> SubmitAsync(
        Guid proId,
        CorporateCaseSubmitRequest request,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, CorporatePermission.CreateCase, cancellationToken);

        if (gate.IsFailure)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(gate.Error!);
        }

        var (user, corporate) = gate.Value;

        if (corporate.PaymentMethod is not { } method)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(
                ErrorCodes.CorporatePaymentMethodRequired,
                "The corporate has no payment method yet, so Finance has to set one before it can submit a case.");
        }

        var prepared = await PrepareAsync(corporate, request, cancellationToken);

        if (prepared.IsFailure)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(prepared.Error!);
        }

        var submission = prepared.Value;
        var now = _clock.UtcNow;
        var price = submission.Resolution.QuoteTotal;
        var currency = CorporateWalletEntry.NormaliseCurrency(submission.Resolution.Currency);

        if (method == CorporatePaymentMethod.WalletTopUp)
        {
            var wallet = await WalletBalanceAsync(corporate.Id, currency, cancellationToken);

            if (wallet.IsFailure)
            {
                return Result<CorporateCaseSubmissionResponse>.Fail(wallet.Error!);
            }

            if (wallet.Value < price)
            {
                return Result<CorporateCaseSubmissionResponse>.Fail(
                    ErrorCodes.CorporateWalletInsufficient,
                    $"The wallet balance {wallet.Value:0.00} {currency} does not cover the submission price {price:0.00} {currency}.");
            }

            var created = await DispatchAsync(user, corporate, submission, cancellationToken);

            if (created.IsFailure)
            {
                return Result<CorporateCaseSubmissionResponse>.Fail(created.Error!);
            }

            _db.CorporateWalletEntries.Add(CorporateWalletEntry.Usage(
                corporate.Id, price, currency, created.Value.ReferenceNumber, recordedBy: null, now));

            _db.CorporateCharges.Add(CorporateCharge.Record(
                corporate.Id,
                price,
                currency,
                CorporateChargeStatus.PaidWallet,
                user.Id,
                now,
                caseId: created.Value.CaseId,
                caseReference: created.Value.ReferenceNumber,
                paidAt: now));

            await _db.SaveChangesAsync(cancellationToken);

            return Result<CorporateCaseSubmissionResponse>.Ok(Submitted(
                method, CorporateChargeStatus.PaidWallet, created.Value));
        }

        if (method == CorporatePaymentMethod.MonthlyInvoice)
        {
            var created = await DispatchAsync(user, corporate, submission, cancellationToken);

            if (created.IsFailure)
            {
                return Result<CorporateCaseSubmissionResponse>.Fail(created.Error!);
            }

            _db.CorporateCharges.Add(CorporateCharge.Record(
                corporate.Id,
                price,
                currency,
                CorporateChargeStatus.Unbilled,
                user.Id,
                now,
                caseId: created.Value.CaseId,
                caseReference: created.Value.ReferenceNumber));

            await _db.SaveChangesAsync(cancellationToken);

            return Result<CorporateCaseSubmissionResponse>.Ok(Submitted(
                method, CorporateChargeStatus.Unbilled, created.Value));
        }

        var payload = new CorporateCaseSubmitRequest(
            submission.ApplicantName,
            submission.ApplicantEmail,
            submission.ApplicantPhone,
            submission.SubjectName,
            submission.PackageCode,
            submission.SelectedOptional,
            request.Documents);

        var held = CorporatePendingSubmission.Hold(
            corporate.Id, user.Id, JsonSerializer.Serialize(payload, EventSerializer.Options), price, currency, now);

        _db.CorporatePendingSubmissions.Add(held);

        _db.CorporateCharges.Add(CorporateCharge.Record(
            corporate.Id,
            price,
            currency,
            CorporateChargeStatus.AwaitingPayment,
            user.Id,
            now,
            pendingSubmissionId: held.Id));

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateCaseSubmissionResponse>.Ok(new CorporateCaseSubmissionResponse(
            "awaiting_payment",
            CorporatePaymentMethods.ToCode(method),
            CorporateChargeStatuses.ToCode(CorporateChargeStatus.AwaitingPayment),
            null,
            new CorporatePendingSubmissionResponse(
                held.Id,
                held.Amount,
                held.Currency,
                $"Transfer {held.Amount:0.00} {held.Currency} and record the payment reference to release the case.",
                held.CreatedAt)));
    }

    private static CorporateCaseSubmissionResponse Submitted(
        CorporatePaymentMethod method,
        CorporateChargeStatus status,
        CorporateCaseCreatedResponse created) =>
        new("submitted", CorporatePaymentMethods.ToCode(method), CorporateChargeStatuses.ToCode(status),
            created, null);

    private async Task<Result<decimal>> WalletBalanceAsync(
        Guid corporateId,
        string currency,
        CancellationToken cancellationToken)
    {
        var entries = await _db.CorporateWalletEntries.AsNoTracking()
            .Where(entry => entry.CorporateId == corporateId)
            .Select(entry => new { entry.SignedAmount, entry.Currency })
            .ToArrayAsync(cancellationToken);

        var walletCurrency = entries.Select(entry => entry.Currency).FirstOrDefault();

        if (walletCurrency is not null && !string.Equals(walletCurrency, currency, StringComparison.Ordinal))
        {
            return Result<decimal>.Fail(
                ErrorCodes.CorporateWalletCurrencyMismatch,
                $"This wallet is held in {walletCurrency}; a charge in {currency} is not accepted.");
        }

        return Result<decimal>.Ok(entries.Sum(entry => entry.SignedAmount));
    }

    /// <summary>
    /// Releases a held pay-on-submit submission (roadmap item 19, slice 6): the payment reference must be
    /// present and unused, the amount (when given) must cover the held price, and only then does the case
    /// reach CaseEngine. The charge turns <c>paid_on_submit</c> and the original submitter is stamped on the
    /// case, even when somebody else records the payment.
    /// </summary>
    public async Task<Result<CorporateCaseSubmissionResponse>> PayAsync(
        Guid proId,
        Guid submissionId,
        CorporateSubmissionPaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, CorporatePermission.CreateCase, cancellationToken);

        if (gate.IsFailure)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(gate.Error!);
        }

        var (user, corporate) = gate.Value;

        var held = await _db.CorporatePendingSubmissions.FirstOrDefaultAsync(
            item => item.Id == submissionId && item.CorporateId == corporate.Id, cancellationToken);

        if (held is null)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(
                ErrorCodes.CorporatePendingSubmissionNotFound, "No such submission in this corporate.");
        }

        if (held.ReleasedAt is not null)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(
                AppError.Validation("submission", "This submission has already been released."));
        }

        var charge = await _db.CorporateCharges.FirstOrDefaultAsync(
            item => item.PendingSubmissionId == submissionId, cancellationToken);

        if (charge is null || charge.Status != CorporateChargeStatus.AwaitingPayment)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(
                AppError.Validation("submission", "This submission has no open charge."));
        }

        var reference = (request.PaymentReference ?? string.Empty).Trim();

        if (reference.Length is 0 or > 100)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(
                ErrorCodes.CorporatePaymentReferenceInvalid, "A payment reference is required.");
        }

        if (request.Amount is { } amount && amount < charge.Amount)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(AppError.Validation(
                "amount", $"The amount must cover the submission price {charge.Amount:0.00} {charge.Currency}."));
        }

        if (await _db.CorporateCharges.AnyAsync(
                item => item.PaymentReference == reference && item.Id != charge.Id, cancellationToken))
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(
                ErrorCodes.CorporatePaymentReferenceInvalid,
                $"Payment reference '{reference}' already settles another charge.");
        }

        var now = _clock.UtcNow;

        if (request.PaidAt is { } paidAt && paidAt > now)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(
                AppError.Validation("paidAt", "The payment date cannot be in the future."));
        }

        var payload = JsonSerializer.Deserialize<CorporateCaseSubmitRequest>(
            held.RequestJson, EventSerializer.Options);

        if (payload is null)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(
                AppError.Validation("submission", "The held submission could not be read."));
        }

        var submitter = await _db.Pros.AsNoTracking()
            .FirstOrDefaultAsync(member => member.Id == held.SubmittedByProId, cancellationToken) ?? user;

        var prepared = await PrepareAsync(corporate, payload, cancellationToken);

        if (prepared.IsFailure)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(prepared.Error!);
        }

        var created = await DispatchAsync(submitter, corporate, prepared.Value, cancellationToken);

        if (created.IsFailure)
        {
            return Result<CorporateCaseSubmissionResponse>.Fail(created.Error!);
        }

        charge.MarkPaid(CorporateChargeStatus.PaidOnSubmit, reference, request.PaidAt ?? now);
        charge.AttachCase(created.Value.CaseId, created.Value.ReferenceNumber);
        held.Release(created.Value.CaseId, created.Value.ReferenceNumber, now);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateCaseSubmissionResponse>.Ok(new CorporateCaseSubmissionResponse(
            "submitted",
            CorporatePaymentMethods.ToCode(CorporatePaymentMethod.PayOnSubmit),
            CorporateChargeStatuses.ToCode(CorporateChargeStatus.PaidOnSubmit),
            created.Value,
            null));
    }

    /// <summary>
    /// Validates the request, resolves the package against the corporate's client and finds the applicant
    /// row - everything the submission needs before anything is created or charged.
    /// </summary>
    private async Task<Result<PreparedSubmission>> PrepareAsync(
        Corporate corporate,
        CorporateCaseSubmitRequest request,
        CancellationToken cancellationToken)
    {
        if (corporate.ClientId is not { } clientId)
        {
            return Result<PreparedSubmission>.Fail(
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
            return Result<PreparedSubmission>.Fail(AppError.Validation(errors));
        }

        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(row => row.Id == clientId, cancellationToken);

        if (client is null || !client.IsActive)
        {
            return Result<PreparedSubmission>.Fail(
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
            return Result<PreparedSubmission>.Fail(resolved.Error!);
        }

        var email = Applicant.NormaliseEmail(request.ApplicantEmail);
        var externalId = Applicant.ComposeExternalId(client.ClientCode, email);

        var existing = await _db.Applicants
            .FirstOrDefaultAsync(row => row.ExternalId == externalId, cancellationToken);

        if (existing is not null && !existing.IsActive)
        {
            return Result<PreparedSubmission>.Fail(
                ErrorCodes.ApplicantInactive, "This applicant account is deactivated.");
        }

        var documents = (request.Documents ?? [])
            .Select(document => new ApplicantIntakeDocument(
                (document.CheckCode ?? string.Empty).Trim(),
                (document.FileName ?? string.Empty).Trim(),
                (document.ContentType ?? "application/octet-stream").Trim(),
                document.ContentBase64 ?? string.Empty,
                document.Values))
            .ToArray();

        return Result<PreparedSubmission>.Ok(new PreparedSubmission(
            client,
            resolved.Value,
            packageCode,
            selectedOptional,
            request.ApplicantName!.Trim(),
            email,
            string.IsNullOrWhiteSpace(request.ApplicantPhone) ? null : request.ApplicantPhone.Trim(),
            string.IsNullOrWhiteSpace(request.SubjectName) ? null : request.SubjectName.Trim(),
            documents,
            existing));
    }

    /// <summary>
    /// Sends the prepared submission to CaseEngine, creating the applicant row when it is new, recording the
    /// applicant's activity and auditing the submission - one unit of work, so a refused intake leaves no
    /// applicant row behind.
    /// </summary>
    private async Task<Result<CorporateCaseCreatedResponse>> DispatchAsync(
        Pro user,
        Corporate corporate,
        PreparedSubmission prepared,
        CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;
        var isNewApplicant = prepared.ExistingApplicant is null;

        var applicant = prepared.ExistingApplicant ?? Applicant.RegisterOnBehalf(
            prepared.Client.ClientCode,
            prepared.ApplicantEmail,
            prepared.ApplicantName,
            prepared.ApplicantPhone,
            now);

        var created = await _cases.SubmitIntakeAsync(
            new ApplicantIntakeRequest(
                applicant.Id.ToString("D"),
                prepared.ApplicantName,
                prepared.ApplicantEmail,
                prepared.Client.ClientCode,
                prepared.SubjectName,
                prepared.ApplicantPhone,
                prepared.Resolution.PackageCode ?? prepared.PackageCode,
                prepared.SelectedOptional,
                prepared.Documents,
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
            $"Case {created.Value.ReferenceNumber} submitted for {prepared.ApplicantEmail} by {user.FullName}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateCaseCreatedResponse>.Ok(new CorporateCaseCreatedResponse(
            created.Value.CaseId,
            created.Value.ReferenceNumber,
            prepared.Client.ClientCode,
            applicant.Id.ToString("D"),
            prepared.ApplicantName,
            prepared.ApplicantEmail,
            created.Value.PackageCode ?? prepared.Resolution.PackageCode ?? prepared.PackageCode,
            created.Value.Stage,
            created.Value.Status,
            created.Value.PortalStatus,
            created.Value.SubmittedAt,
            user.Id,
            user.FullName));
    }

    private sealed record PreparedSubmission(
        Client Client,
        IntakeResolution Resolution,
        string PackageCode,
        string[] SelectedOptional,
        string ApplicantName,
        string ApplicantEmail,
        string? ApplicantPhone,
        string? SubjectName,
        ApplicantIntakeDocument[] Documents,
        Applicant? ExistingApplicant);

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

/// <summary>A pay-on-submit submission that is held until its payment reference is recorded.</summary>
public sealed record CorporatePendingSubmissionResponse(
    Guid SubmissionId,
    decimal Amount,
    string Currency,
    string PaymentInstructions,
    DateTimeOffset CreatedAt);

/// <summary>
/// What a submission answers: <c>submitted</c> with the created case, or <c>awaiting_payment</c> with the
/// held submission to pay (roadmap item 19, slice 6).
/// </summary>
public sealed record CorporateCaseSubmissionResponse(
    string Status,
    string PaymentMethod,
    string? ChargeStatus,
    CorporateCaseCreatedResponse? Case,
    CorporatePendingSubmissionResponse? PendingSubmission);

/// <summary>The payment reference that releases a held submission: the reference, when it was paid, and the amount.</summary>
public sealed record CorporateSubmissionPaymentRequest(
    string? PaymentReference,
    DateTimeOffset? PaidAt = null,
    decimal? Amount = null);

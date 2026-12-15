using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// The applicant's own record: read it, edit it, and compose the dashboard that sign-in returns. The edit is
/// locked while a case is in flight - the case is the record of what was validated, and changing the name or
/// date of birth under a running check would make the report describe somebody else. The lock fails closed: if
/// CaseEngine cannot be read the edit is refused rather than allowed blindly.
/// </summary>
public sealed class ApplicantProfiles
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantCredentials _credentials;
    private readonly IApplicantCaseGateway _cases;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;

    public ApplicantProfiles(
        OptimumCoreDbContext db,
        ApplicantCredentials credentials,
        IApplicantCaseGateway cases,
        UserAuditLog audit,
        ISystemClock clock)
    {
        _db = db;
        _credentials = credentials;
        _cases = cases;
        _audit = audit;
        _clock = clock;
    }

    public async Task<Result<ApplicantProfileResponse>> GetAsync(
        Guid applicantId,
        CancellationToken cancellationToken = default)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        return applicant is null
            ? NotFound()
            : applicant.IsActive
                ? Result<ApplicantProfileResponse>.Ok(ApplicantProfileResponse.From(applicant))
                : Inactive();
    }

    public async Task<Result<ApplicantProfileResponse>> UpdateAsync(
        Guid applicantId,
        ApplicantProfileUpdateRequest request,
        CancellationToken cancellationToken = default)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return NotFound();
        }

        if (!applicant.IsActive)
        {
            return Inactive();
        }

        var cases = await _cases.GetAsync(applicantId, cancellationToken);

        if (cases.IsFailure)
        {
            return Result<ApplicantProfileResponse>.Fail(cases.Error!);
        }

        if (cases.Value.HasOpenCase)
        {
            return Result<ApplicantProfileResponse>.Fail(ErrorCodes.CaseInProgress,
                "A case is in progress, so your profile details are locked until it is finalised.");
        }

        var errors = Validate(request);

        if (errors.Count > 0)
        {
            return Result<ApplicantProfileResponse>.Fail(AppError.Validation(errors));
        }

        applicant.UpdateProfile(
            _clock.UtcNow,
            request.FullName,
            request.FirstName,
            request.LastName,
            request.FatherName,
            request.PhoneNumber,
            request.DateOfBirth,
            request.Gender,
            request.Nationality);

        _audit.RecordFor(
            applicant.Id,
            applicant.FullName,
            UserAuditActions.ApplicantProfileUpdated,
            AuditEntityTypes.Applicant,
            applicant.Id,
            $"Applicant {applicant.Email} updated their profile.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantProfileResponse>.Ok(ApplicantProfileResponse.From(applicant));
    }

    public async Task<Result<ApplicantDashboardResponse>> GetDashboardAsync(
        Guid applicantId,
        CancellationToken cancellationToken = default)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<ApplicantDashboardResponse>.Fail(ErrorCodes.ApplicantNotFound, NotFoundMessage());
        }

        if (!applicant.IsActive)
        {
            return Result<ApplicantDashboardResponse>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        return Result<ApplicantDashboardResponse>.Ok(await ComposeAsync(applicant, cancellationToken));
    }

    /// <summary>
    /// The landing page: profile, uploaded documents, and the applicant's cases with their current status. The
    /// case list degrades rather than fails - an unreachable CaseEngine answers with <c>casesUnavailable</c> so
    /// a signed-in applicant is not locked out of their own page by a neighbour's outage.
    /// </summary>
    public async Task<ApplicantDashboardResponse> ComposeAsync(
        Applicant applicant,
        CancellationToken cancellationToken = default)
    {
        var documents = await _db.ApplicantDocuments
            .AsNoTracking()
            .Where(document => document.ApplicantId == applicant.Id)
            .OrderByDescending(document => document.UploadedAt)
            .Select(document => new ApplicantDocumentResponse(
                document.Id,
                document.DocumentType,
                document.FileName,
                document.ContentType,
                document.SizeBytes,
                document.Sha256,
                document.UploadedAt))
            .ToArrayAsync(cancellationToken);

        var cases = await _cases.GetAsync(applicant.Id, cancellationToken);

        var summaries = cases.IsSuccess
            ? cases.Value.Cases
                .Select(item => new ApplicantCaseSummary(
                    item.CaseId,
                    item.ReferenceNumber,
                    item.Stage,
                    item.Status,
                    item.PortalStatus,
                    item.PackageCode,
                    item.SubmittedAt,
                    item.LastTransitionAt,
                    item.ClosedAt,
                    item.IsOpen))
                .ToArray()
            : [];

        var client = string.IsNullOrWhiteSpace(applicant.CustomerId)
            ? null
            : await _db.Clients.AsNoTracking().FirstOrDefaultAsync(
                row => row.ClientCodeNormalized == Client.Normalize(applicant.CustomerId!),
                cancellationToken);

        return new ApplicantDashboardResponse(
            ApplicantProfileResponse.From(applicant),
            summaries.Any(item => item.IsOpen),
            cases.IsFailure,
            summaries,
            documents,
            client?.PaymentType ?? PaymentTypes.B2B);
    }

    private Dictionary<string, string[]> Validate(ApplicantProfileUpdateRequest request)
    {
        var errors = new Dictionary<string, string[]>();
        var today = DateOnly.FromDateTime(_clock.UtcNow.UtcDateTime);

        if (request.FullName is { Length: > 200 })
        {
            errors["fullName"] = ["A full name cannot be longer than 200 characters."];
        }

        if (request.FirstName is { Length: > 100 })
        {
            errors["firstName"] = ["A first name cannot be longer than 100 characters."];
        }

        if (request.LastName is { Length: > 100 })
        {
            errors["lastName"] = ["A last name cannot be longer than 100 characters."];
        }

        if (request.FatherName is { Length: > 100 })
        {
            errors["fatherName"] = ["A father name cannot be longer than 100 characters."];
        }

        if (request.PhoneNumber is { Length: > 32 })
        {
            errors["phoneNumber"] = ["A phone number cannot be longer than 32 characters."];
        }

        if (request.DateOfBirth is { } dateOfBirth && dateOfBirth >= today)
        {
            errors["dateOfBirth"] = ["The date of birth must be in the past."];
        }

        if (!string.IsNullOrWhiteSpace(request.Gender)
            && request.Gender.Trim().ToUpperInvariant() is not ("M" or "F"))
        {
            errors["gender"] = ["Gender must be M or F."];
        }

        if (!string.IsNullOrWhiteSpace(request.Nationality)
            && (request.Nationality.Trim().Length is not (2 or 3)
                || !request.Nationality.Trim().All(char.IsAsciiLetter)))
        {
            errors["nationality"] = ["A nationality is a 2 or 3 letter country code."];
        }

        return errors;
    }

    private static Result<ApplicantProfileResponse> NotFound() =>
        Result<ApplicantProfileResponse>.Fail(ErrorCodes.ApplicantNotFound, NotFoundMessage());

    private static Result<ApplicantProfileResponse> Inactive() =>
        Result<ApplicantProfileResponse>.Fail(
            ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");

    private static string NotFoundMessage() => "No applicant account exists with that id.";
}

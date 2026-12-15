using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantDrafts
{
    /// <summary>Creates a draft when no number is supplied, otherwise updates the owned draft in place.</summary>
    public async Task<Result<ApplicantDraftResponse>> SaveAsync(
        Guid applicantId,
        SaveApplicantDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        var owner = await LoadOwnerAsync(applicantId, cancellationToken);

        if (owner.IsFailure)
        {
            return Result<ApplicantDraftResponse>.Fail(owner.Error!);
        }

        if (string.IsNullOrWhiteSpace(request.PackageCode))
        {
            return Result<ApplicantDraftResponse>.Fail(
                AppError.Validation("packageCode", "A package code is required."));
        }

        var packageCode = CoreCheckPackage.Normalize(request.PackageCode);

        var package = await _db.ClientCheckPackages
            .AsNoTracking()
            .FirstOrDefaultAsync(
                row => row.ClientId == owner.Value.Client.Id
                       && row.Status == ConfigurationStatus.Active
                       && row.PackageCode == packageCode,
                cancellationToken);

        if (package is null)
        {
            return Result<ApplicantDraftResponse>.Fail(
                ErrorCodes.ClientPackageNotFound,
                $"Package '{packageCode}' is not offered to this applicant.");
        }

        var schema = CheckPackageSchema.Parse(package.DefinitionJson);
        var selectedOptional = (request.SelectedOptionalChecks ?? [])
            .Select(CoreCheckDefinition.Normalize)
            .Where(code => code.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var unknown = selectedOptional
            .Where(code => schema is null || !schema.Checks.Any(member =>
                member.IsOptional && string.Equals(member.CheckCode, code, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        if (unknown.Length > 0)
        {
            return Result<ApplicantDraftResponse>.Fail(AppError.Validation(
                "selectedOptionalChecks",
                $"Optional check(s) {string.Join(", ", unknown)} are not optional members of package '{packageCode}'."));
        }

        var data = request.Data ?? new ApplicantDraftData();
        var now = _clock.UtcNow;
        ApplicantDraft draft;

        if (string.IsNullOrWhiteSpace(request.DraftNumber))
        {
            var number = await ApplicantDraftNumbers.NextAsync(
                _db, now, owner.Value.Client.ClientCode, cancellationToken);

            draft = ApplicantDraft.Open(number, applicantId, owner.Value.Client.ClientCode, now);
            _db.ApplicantDrafts.Add(draft);
        }
        else
        {
            var existing = await LoadDraftAsync(applicantId, request.DraftNumber, cancellationToken);

            if (existing is null)
            {
                return Result<ApplicantDraftResponse>.Fail(
                    ErrorCodes.NotFound, $"Draft '{request.DraftNumber}' does not exist.");
            }

            if (existing.Status != ApplicantDraftStatus.Draft)
            {
                return Result<ApplicantDraftResponse>.Fail(
                    ErrorCodes.Conflict, "A submitted application is read-only.");
            }

            draft = existing;
        }

        var dataErrors = await ValidateDraftDataAsync(
            schema, selectedOptional, data, draft.DraftNumber, applicantId, cancellationToken);

        if (dataErrors.Count > 0)
        {
            return Result<ApplicantDraftResponse>.Fail(AppError.Validation(dataErrors));
        }

        draft.Save(
            packageCode,
            JsonSerializer.Serialize(selectedOptional, EventSerializer.Options),
            JsonSerializer.Serialize(data, EventSerializer.Options),
            now);

        await _activities.AppendAsync(
            applicantId,
            ApplicantActivityActions.DraftSaved,
            nameof(ApplicantDraft),
            draft.Id.ToString("D"),
            draft.DraftNumber,
            null,
            $"Draft {draft.DraftNumber} saved for package {packageCode}.",
            cancellationToken: cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantDraftResponse>.Ok(ToResponse(draft));
    }
}

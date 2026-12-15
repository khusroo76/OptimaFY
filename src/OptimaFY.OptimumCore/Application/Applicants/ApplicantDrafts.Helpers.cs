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
    private sealed record DraftOwner(Applicant Applicant, Client Client);

    private async Task<Result<DraftOwner>> LoadOwnerAsync(
        Guid applicantId,
        CancellationToken cancellationToken)
    {
        var applicant = await _credentials.FindByIdAsync(applicantId, cancellationToken);

        if (applicant is null)
        {
            return Result<DraftOwner>.Fail(
                ErrorCodes.ApplicantNotFound, "No applicant account exists with that id.");
        }

        if (!applicant.IsActive)
        {
            return Result<DraftOwner>.Fail(
                ErrorCodes.ApplicantInactive, "This account is deactivated. Contact your client administrator.");
        }

        if (string.IsNullOrWhiteSpace(applicant.CustomerId))
        {
            return Result<DraftOwner>.Fail(ErrorCodes.ClientNotFound, "This applicant is not linked to a client.");
        }

        var folded = Client.Normalize(applicant.CustomerId);

        var client = await _db.Clients
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientCodeNormalized == folded, cancellationToken);

        return client is null
            ? Result<DraftOwner>.Fail(ErrorCodes.ClientNotFound, $"Client '{folded}' does not exist.")
            : !client.IsActive
                ? Result<DraftOwner>.Fail(ErrorCodes.ClientInactive, $"Client '{client.ClientCode}' is deactivated.")
                : Result<DraftOwner>.Ok(new DraftOwner(applicant, client));
    }

    private async Task<ApplicantDraft?> LoadDraftAsync(
        Guid applicantId,
        string draftNumber,
        CancellationToken cancellationToken)
    {
        var wanted = (draftNumber ?? string.Empty).Trim();

        return await _db.ApplicantDrafts.FirstOrDefaultAsync(
            draft => draft.ApplicantId == applicantId && draft.DraftNumber == wanted,
            cancellationToken);
    }

    private async Task<Dictionary<string, string[]>> ValidateDraftDataAsync(
        CheckPackageSchema? schema,
        IReadOnlyCollection<string> selectedOptional,
        ApplicantDraftData data,
        string applicationNumber,
        Guid applicantId,
        CancellationToken cancellationToken)
    {
        var errors = new Dictionary<string, string[]>();
        var checks = data.Checks ?? [];
        var allowed = new HashSet<string>(
            (schema?.Checks.Select(member => member.CheckCode) ?? []).Concat(selectedOptional),
            StringComparer.OrdinalIgnoreCase);

        var duplicateReferences = checks
            .GroupBy(check => (check.CheckReference ?? string.Empty).Trim(), StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .Where(key => key.Length > 0)
            .ToArray();

        if (duplicateReferences.Length > 0)
        {
            errors["checks"] = [$"Duplicate check reference(s): {string.Join(", ", duplicateReferences)}."];
        }

        foreach (var check in checks)
        {
            var code = (check.CheckCode ?? string.Empty).Trim().ToUpperInvariant();

            if (string.IsNullOrWhiteSpace(check.CheckReference))
            {
                errors["checks"] = ["Every check needs a check reference."];
            }

            if (code.Length == 0)
            {
                errors["checks"] = ["Every check needs a check code."];
                continue;
            }

            if (!allowed.Contains(code))
            {
                errors[$"checks.{code}"] = [$"Check '{code}' is not part of package '{schema?.Code}'."];
                continue;
            }

            var documentIds = (check.DocumentIds ?? []).Distinct().ToArray();

            if (documentIds.Length == 0)
            {
                continue;
            }

            var documents = await _documents.LoadAsync(
                applicantId, applicationNumber, documentIds, cancellationToken);

            if (documents.Count != documentIds.Length)
            {
                errors[$"checks.{code}.documents"] = ["One or more documents do not belong to this application."];
                continue;
            }

            if (documents.Any(document => !string.Equals(document.CheckCode, code, StringComparison.OrdinalIgnoreCase)))
            {
                errors[$"checks.{code}.documents"] = ["A document is attached to a different check."];
            }
        }

        return errors;
    }

    private static ApplicantDraftData ParseData(ApplicantDraft draft) =>
        string.IsNullOrWhiteSpace(draft.DataJson)
            ? new ApplicantDraftData()
            : JsonSerializer.Deserialize<ApplicantDraftData>(draft.DataJson, EventSerializer.Options)
              ?? new ApplicantDraftData();

    private static string[] ParseSelectedOptional(ApplicantDraft draft) =>
        string.IsNullOrWhiteSpace(draft.SelectedOptionalChecksJson)
            ? []
            : JsonSerializer.Deserialize<string[]>(draft.SelectedOptionalChecksJson, EventSerializer.Options) ?? [];

    private static ApplicantDraftResponse ToResponse(ApplicantDraft draft) => new(
        draft.Id,
        draft.DraftNumber,
        draft.PackageCode,
        ParseSelectedOptional(draft),
        ParseData(draft),
        draft.Status.ToString(),
        draft.CaseId,
        draft.CaseReference,
        draft.CreatedAt,
        draft.UpdatedAt,
        draft.SubmittedAt,
        draft.ReminderCount,
        draft.LastReminderAt,
        draft.SignerName,
        draft.SignedAt,
        draft.SignedAt is not null,
        draft.LoaPdfSha256);
}

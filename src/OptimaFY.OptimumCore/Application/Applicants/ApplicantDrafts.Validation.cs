using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Application.Intake;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantDrafts
{
    /// <summary>
    /// Resolves the draft against the client's package, validates every check's values against the frozen
    /// schema and requires at least one document per check. A failed resolve is an invalid draft, not an
    /// exception: the portal renders the same errors dictionary either way.
    /// </summary>
    public async Task<Result<ApplicantDraftValidationResponse>> ValidateAsync(
        Guid applicantId,
        string draftNumber,
        CancellationToken cancellationToken = default)
    {
        var owner = await LoadOwnerAsync(applicantId, cancellationToken);

        if (owner.IsFailure)
        {
            return Result<ApplicantDraftValidationResponse>.Fail(owner.Error!);
        }

        var draft = await LoadDraftAsync(applicantId, draftNumber, cancellationToken);

        if (draft is null)
        {
            return Result<ApplicantDraftValidationResponse>.Fail(
                ErrorCodes.NotFound, $"Draft '{draftNumber}' does not exist.");
        }

        var data = ParseData(draft);
        var selectedOptional = ParseSelectedOptional(draft);
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

        var resolved = await _intakes.ResolveAsync(
            new IntakeResolveRequest(
                owner.Value.Client.ClientCode,
                draft.PackageCode,
                null,
                selectedOptional,
                null,
                null),
            cancellationToken);

        if (resolved.IsFailure)
        {
            errors["package"] = [resolved.Error!.Message];

            return Result<ApplicantDraftValidationResponse>.Ok(new ApplicantDraftValidationResponse(
                false, draft.DraftNumber, draft.PackageCode, 0m, string.Empty, errors, [], draft.SignerName, draft.SignedAt));
        }

        var resolution = resolved.Value;
        var draftChecks = data.Checks ?? [];
        var checkResults = new List<ApplicantDraftCheckValidation>();

        foreach (var check in resolution.Checks)
        {
            var match = draftChecks.FirstOrDefault(item =>
                string.Equals(item.CheckCode, check.CheckCode, StringComparison.OrdinalIgnoreCase));

            var documentIds = (match?.DocumentIds ?? []).Distinct().ToArray();

            var documents = await _documents.LoadAsync(
                applicantId, draft.DraftNumber, documentIds, cancellationToken);

            var count = documents.Count(document =>
                string.Equals(document.CheckCode, check.CheckCode, StringComparison.OrdinalIgnoreCase));

            var hasDocument = count > 0;
            var valuesValid = true;

            if (match is null)
            {
                errors[check.CheckCode] = ["This check has not been filled in."];
                valuesValid = false;
            }
            else
            {
                var schema = CheckDefinitionValidator.ParseStored(check.DefinitionJson);

                if (schema.IsFailure)
                {
                    errors[check.CheckCode] = ["The check definition is unreadable."];
                    valuesValid = false;
                }
                else
                {
                    var validated = CheckDataValidator.Validate(schema.Value, match.Values);

                    if (validated.IsFailure)
                    {
                        valuesValid = false;

                        foreach (var (field, messages) in validated.Error!.ValidationErrors
                                     ?? new Dictionary<string, string[]>())
                        {
                            errors[$"{check.CheckCode}.{field}"] = messages;
                        }
                    }
                }

                if (!hasDocument)
                {
                    errors[$"{check.CheckCode}.documents"] = ["At least one document is required for this check."];
                }
                else if (documents.Any(document =>
                             !string.Equals(document.CheckCode, check.CheckCode, StringComparison.OrdinalIgnoreCase)))
                {
                    errors[$"{check.CheckCode}.documents"] = ["A document is attached to a different check."];
                }
            }

            checkResults.Add(new ApplicantDraftCheckValidation(
                check.CheckCode, check.CheckNameEn, check.IsOptional, hasDocument, count, valuesValid));
        }

        var isValid = errors.Count == 0;

        if (isValid)
        {
            await _activities.AppendAsync(
                applicantId,
                ApplicantActivityActions.DraftValidated,
                nameof(ApplicantDraft),
                draft.Id.ToString("D"),
                draft.DraftNumber,
                null,
                $"Draft {draft.DraftNumber} passed validation.",
                cancellationToken: cancellationToken);

            await _db.SaveChangesAsync(cancellationToken);
        }

        return Result<ApplicantDraftValidationResponse>.Ok(new ApplicantDraftValidationResponse(
            isValid,
            draft.DraftNumber,
            draft.PackageCode,
            resolution.QuoteTotal,
            resolution.Currency,
            errors,
            checkResults,
            draft.SignerName,
            draft.SignedAt));
    }
}

using System.Globalization;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantDrafts
{
    public const string DeclarationText =
        "I confirm that the information and documents submitted with this application are true and complete " +
        "to the best of my knowledge. I authorise OptimaFY and its client to verify the information provided " +
        "and to run the checks listed above.";

    /// <summary>
    /// The acknowledgment shown before the LOA: only a valid draft gets one, with the checks, the quote and
    /// the declaration the applicant is about to sign.
    /// </summary>
    public async Task<Result<ApplicantDraftAcknowledgmentResponse>> GenerateAcknowledgmentAsync(
        Guid applicantId,
        string draftNumber,
        CancellationToken cancellationToken = default)
    {
        var validation = await ValidateAsync(applicantId, draftNumber, cancellationToken);

        if (validation.IsFailure)
        {
            return Result<ApplicantDraftAcknowledgmentResponse>.Fail(validation.Error!);
        }

        if (!validation.Value.IsValid)
        {
            return Result<ApplicantDraftAcknowledgmentResponse>.Fail(
                AppError.Validation(validation.Value.Errors));
        }

        var owner = await LoadOwnerAsync(applicantId, cancellationToken);

        if (owner.IsFailure)
        {
            return Result<ApplicantDraftAcknowledgmentResponse>.Fail(owner.Error!);
        }

        var draft = await LoadDraftAsync(applicantId, draftNumber, cancellationToken);

        if (draft is null)
        {
            return Result<ApplicantDraftAcknowledgmentResponse>.Fail(
                ErrorCodes.NotFound, $"Draft '{draftNumber}' does not exist.");
        }

        var applicantName = DisplayName(ParseData(draft), owner.Value.Applicant);
        var checkNames = CheckNames(validation.Value);
        var now = _clock.UtcNow;

        var acknowledgmentText =
            $"Application {draft.DraftNumber} for {owner.Value.Client.ClientNameEn}: {string.Join(", ", checkNames)}. "
            + $"Quoted total {validation.Value.QuoteTotal.ToString("0.00", CultureInfo.InvariantCulture)} "
            + $"{validation.Value.Currency}. {DeclarationText}";

        await _activities.AppendAsync(
            applicantId,
            ApplicantActivityActions.AcknowledgmentGenerated,
            nameof(ApplicantDraft),
            draft.Id.ToString("D"),
            draft.DraftNumber,
            null,
            $"Acknowledgment generated for draft {draft.DraftNumber}.",
            cancellationToken: cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantDraftAcknowledgmentResponse>.Ok(new ApplicantDraftAcknowledgmentResponse(
            draft.DraftNumber,
            applicantName,
            owner.Value.Client.ClientCode,
            draft.PackageCode,
            checkNames,
            validation.Value.QuoteTotal,
            validation.Value.Currency,
            now,
            DeclarationText,
            acknowledgmentText));
    }

    internal static string DisplayName(ApplicantDraftData data, Applicant applicant) =>
        string.IsNullOrWhiteSpace(data.Persona?.FullName)
            ? applicant.FullName
            : data.Persona!.FullName!.Trim();

    internal static IReadOnlyList<string> CheckNames(ApplicantDraftValidationResponse validation) =>
        validation.Checks
            .Select(check => string.IsNullOrWhiteSpace(check.CheckNameEn) ? check.CheckCode : check.CheckNameEn)
            .ToArray();
}

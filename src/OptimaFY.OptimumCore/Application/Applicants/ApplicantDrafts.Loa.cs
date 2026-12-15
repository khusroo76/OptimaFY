using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantDrafts
{
    public const long MaxSignatureBytes = 1024 * 1024;

    public async Task<Result<ApplicantLoaHtmlResponse>> GetLoaHtmlAsync(
        Guid applicantId,
        string draftNumber,
        CancellationToken cancellationToken = default)
    {
        var validation = await ValidateAsync(applicantId, draftNumber, cancellationToken);

        if (validation.IsFailure)
        {
            return Result<ApplicantLoaHtmlResponse>.Fail(validation.Error!);
        }

        if (!validation.Value.IsValid)
        {
            return Result<ApplicantLoaHtmlResponse>.Fail(
                AppError.Validation(validation.Value.Errors));
        }

        var owner = await LoadOwnerAsync(applicantId, cancellationToken);

        if (owner.IsFailure)
        {
            return Result<ApplicantLoaHtmlResponse>.Fail(owner.Error!);
        }

        var draft = await LoadDraftAsync(applicantId, draftNumber, cancellationToken);

        if (draft is null)
        {
            return Result<ApplicantLoaHtmlResponse>.Fail(
                ErrorCodes.NotFound, $"Draft '{draftNumber}' does not exist.");
        }

        var html = LoaHtmlBuilder.Build(
            draft.DraftNumber,
            DisplayName(ParseData(draft), owner.Value.Applicant),
            owner.Value.Client.ClientNameEn,
            draft.PackageCode,
            CheckNames(validation.Value),
            validation.Value.QuoteTotal,
            validation.Value.Currency,
            draft.SignerName,
            draft.SignedAt);

        return Result<ApplicantLoaHtmlResponse>.Ok(
            new ApplicantLoaHtmlResponse(draft.DraftNumber, html, draft.SignedAt is not null, draft.SignedAt));
    }

    public async Task<Result<ApplicantLoaPdfResponse>> GetLoaPdfAsync(
        Guid applicantId,
        string draftNumber,
        CancellationToken cancellationToken = default)
    {
        var draft = await LoadDraftAsync(applicantId, draftNumber, cancellationToken);

        if (draft is null)
        {
            return Result<ApplicantLoaPdfResponse>.Fail(
                ErrorCodes.NotFound, $"Draft '{draftNumber}' does not exist.");
        }

        return draft.LoaPdf is null || draft.LoaPdfSha256 is null
            ? Result<ApplicantLoaPdfResponse>.Fail(
                ErrorCodes.Conflict, "The LOA has not been signed yet.")
            : Result<ApplicantLoaPdfResponse>.Ok(new ApplicantLoaPdfResponse(
                draft.DraftNumber, draft.LoaPdfSha256, Convert.ToBase64String(draft.LoaPdf), draft.SignedAt));
    }
}

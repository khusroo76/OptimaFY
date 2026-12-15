using System.Security.Cryptography;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantDrafts
{
    /// <summary>
    /// Records the applicant's signature (a JPEG image or a typed name), renders the signed LOA PDF and
    /// stores both with the draft. The case is still not created here.
    /// </summary>
    public async Task<Result<ApplicantSignatureResponse>> SignAsync(
        Guid applicantId,
        string draftNumber,
        ApplicantSignatureRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.SignerName))
        {
            return Result<ApplicantSignatureResponse>.Fail(
                AppError.Validation("signerName", "A signer name is required."));
        }

        var owner = await LoadOwnerAsync(applicantId, cancellationToken);

        if (owner.IsFailure)
        {
            return Result<ApplicantSignatureResponse>.Fail(owner.Error!);
        }

        var draft = await LoadDraftAsync(applicantId, draftNumber, cancellationToken);

        if (draft is null)
        {
            return Result<ApplicantSignatureResponse>.Fail(
                ErrorCodes.NotFound, $"Draft '{draftNumber}' does not exist.");
        }

        if (draft.Status != ApplicantDraftStatus.Draft)
        {
            return Result<ApplicantSignatureResponse>.Fail(
                ErrorCodes.Conflict, "A submitted application can no longer be re-signed.");
        }

        var validation = await ValidateAsync(applicantId, draftNumber, cancellationToken);

        if (validation.IsFailure)
        {
            return Result<ApplicantSignatureResponse>.Fail(validation.Error!);
        }

        if (!validation.Value.IsValid)
        {
            return Result<ApplicantSignatureResponse>.Fail(AppError.Validation(validation.Value.Errors));
        }

        var image = DecodeSignatureImage(
            request.SignatureImageBase64, request.SignatureContentType, out var imageError);

        if (imageError is not null)
        {
            return Result<ApplicantSignatureResponse>.Fail(imageError);
        }

        var now = _clock.UtcNow;
        var signerName = request.SignerName.Trim();
        var applicantName = DisplayName(ParseData(draft), owner.Value.Applicant);
        var checkNames = CheckNames(validation.Value);

        var html = LoaHtmlBuilder.Build(
            draft.DraftNumber,
            applicantName,
            owner.Value.Client.ClientNameEn,
            draft.PackageCode,
            checkNames,
            validation.Value.QuoteTotal,
            validation.Value.Currency,
            signerName,
            now);

        var pdf = _loa.Render(new LoaPdfModel(
            draft.DraftNumber,
            applicantName,
            owner.Value.Client.ClientNameEn,
            draft.PackageCode,
            checkNames,
            validation.Value.QuoteTotal,
            validation.Value.Currency,
            signerName,
            now,
            image));

        var sha256 = Convert.ToHexString(SHA256.HashData(pdf)).ToLowerInvariant();

        draft.RecordSignature(signerName, image, image is null ? null : "image/jpeg", html, pdf, sha256, now);

        await _activities.AppendAsync(
            applicantId,
            ApplicantActivityActions.LoaSigned,
            nameof(ApplicantDraft),
            draft.Id.ToString("D"),
            draft.DraftNumber,
            null,
            $"LOA {draft.DraftNumber} signed by {signerName} (PDF sha256 {sha256}).",
            cancellationToken: cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantSignatureResponse>.Ok(new ApplicantSignatureResponse(
            draft.DraftNumber, signerName, now, sha256, Convert.ToBase64String(pdf)));
    }
}

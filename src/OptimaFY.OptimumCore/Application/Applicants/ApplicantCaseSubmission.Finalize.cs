using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Intake;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantCaseSubmission
{
    private async Task<Result<ApplicantCaseCreatedResponse>> FinalizeAsync(
        Guid applicantId,
        Client client,
        ApplicantDraft draft,
        ApplicantCaseCreated created,
        IntakeResolution resolution,
        ApplicantPayment? payment,
        string applicantName,
        CancellationToken cancellationToken)
    {
        var now = _clock.UtcNow;

        payment?.AttachCase(created.ReferenceNumber);
        draft.MarkSubmitted(created.CaseId, created.ReferenceNumber, now);

        await _documents.AttachToCaseAsync(
            applicantId, draft.DraftNumber, created.ReferenceNumber, cancellationToken);

        await _activities.AppendAsync(
            applicantId,
            ApplicantActivityActions.CaseCreated,
            "Case",
            created.CaseId.ToString("D"),
            draft.DraftNumber,
            created.ReferenceNumber,
            $"Case {created.ReferenceNumber} created from draft {draft.DraftNumber}.",
            cancellationToken: cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ApplicantCaseCreatedResponse>.Ok(new ApplicantCaseCreatedResponse(
            created.CaseId,
            created.ReferenceNumber,
            draft.DraftNumber,
            client.ClientCode,
            applicantId.ToString("D"),
            applicantName,
            created.Stage,
            created.Status,
            created.PortalStatus,
            created.PackageCode ?? draft.PackageCode,
            resolution.QuoteTotal,
            resolution.Currency,
            client.PaymentType,
            payment?.PaymentReference,
            payment is null ? null : ApplicantPaymentStatus.Recorded.ToString(),
            created.SubmittedAt,
            NotificationQueued: true));
    }

    private static ApplicantPaymentQuote BuildQuote(
        IntakeResolution resolution,
        string fallbackPackageCode,
        IReadOnlyList<string> selectedOptional)
    {
        var optional = resolution.Checks
            .Where(check => check.IsOptional && selectedOptional.Contains(
                check.CheckCode, StringComparer.OrdinalIgnoreCase))
            .Select(check => new ApplicantPaymentCheckItem(check.CheckCode, check.UnitCost))
            .ToArray();

        return new ApplicantPaymentQuote(
            resolution.PackageCode ?? fallbackPackageCode,
            resolution.PackagePrice,
            resolution.Currency,
            resolution.QuoteTotal,
            resolution.Checks.Count,
            optional.Select(item => item.Code!).ToArray(),
            optional);
    }

    private async Task<IReadOnlyList<ApplicantIntakeDocument>> BuildDocumentsAsync(
        Guid applicantId,
        ApplicantDraft draft,
        ApplicantDraftData data,
        IntakeResolution resolution,
        CancellationToken cancellationToken)
    {
        var documents = new List<ApplicantIntakeDocument>();

        foreach (var check in resolution.Checks)
        {
            var draftCheck = (data.Checks ?? []).FirstOrDefault(item =>
                string.Equals(item.CheckCode, check.CheckCode, StringComparison.OrdinalIgnoreCase));

            var ids = (draftCheck?.DocumentIds ?? []).Distinct().ToArray();

            var stored = await _documents.LoadAsync(applicantId, draft.DraftNumber, ids, cancellationToken);
            var first = true;

            foreach (var document in stored
                         .Where(row => string.Equals(row.CheckCode, check.CheckCode, StringComparison.OrdinalIgnoreCase))
                         .OrderBy(row => row.UploadedAt))
            {
                documents.Add(new ApplicantIntakeDocument(
                    check.CheckCode,
                    document.FileName,
                    document.ContentType,
                    Convert.ToBase64String(document.Content),
                    first ? draftCheck?.Values : null));

                first = false;
            }
        }

        return documents;
    }
}

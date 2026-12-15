using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantPayments
{
    private async Task<Result<ApplicantPayment?>> RecordAsync(
        Guid applicantId,
        Client client,
        string draftNumber,
        ApplicantPaymentDetailsRequest details,
        ApplicantPaymentQuote quote,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var reference = details.PaymentReference!.Trim();

        var existing = await _db.ApplicantPayments
            .FirstOrDefaultAsync(payment => payment.PaymentReference == reference, cancellationToken);

        ApplicantPayment record;

        if (existing is not null)
        {
            if (existing.ApplicantId != applicantId || existing.Status != ApplicantPaymentStatus.Rejected)
            {
                return Result<ApplicantPayment?>.Fail(
                    ErrorCodes.Conflict, $"Payment reference '{reference}' has already been recorded.");
            }

            existing.ReRecord(
                draftNumber,
                details.PaidAt!.Value,
                details.Amount!.Value,
                quote.Currency,
                quote.PackageCode,
                quote.PackageCost,
                SerializeItems(details.AdditionalChecks),
                details.CheckCount ?? quote.CheckCount,
                details.Total ?? details.Amount.Value,
                Actor(),
                Activity.Current?.Id,
                now);

            record = existing;
        }
        else
        {
            record = ApplicantPayment.Record(
                applicantId,
                client.ClientCode,
                draftNumber,
                PaymentTypes.B2C,
                reference,
                details.PaidAt!.Value,
                details.Amount!.Value,
                quote.Currency,
                quote.PackageCode,
                quote.PackageCost,
                SerializeItems(details.AdditionalChecks),
                details.CheckCount ?? quote.CheckCount,
                details.Total ?? details.Amount.Value,
                Actor(),
                Activity.Current?.Id,
                now);

            _db.ApplicantPayments.Add(record);
        }

        await _activities.AppendAsync(
            applicantId,
            ApplicantActivityActions.PaymentRecorded,
            nameof(ApplicantPayment),
            record.Id.ToString("D"),
            draftNumber,
            null,
            $"Payment {reference} recorded for " +
            $"{details.Amount!.Value.ToString("0.00", CultureInfo.InvariantCulture)} {quote.Currency}.",
            cancellationToken: cancellationToken);

        return Result<ApplicantPayment?>.Ok(record);
    }

    public async Task MarkRejectedAsync(
        ApplicantPayment payment,
        string reason,
        CancellationToken cancellationToken = default)
    {
        payment.MarkRejected(reason, _clock.UtcNow);

        await _activities.AppendAsync(
            payment.ApplicantId,
            ApplicantActivityActions.PaymentRejected,
            nameof(ApplicantPayment),
            payment.Id.ToString("D"),
            payment.DraftNumber,
            payment.CaseReference,
            $"Payment {payment.PaymentReference} rejected: {reason}",
            cancellationToken: cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<ApplicantPayment?> FindForCaseAsync(
        Guid applicantId,
        string caseReference,
        CancellationToken cancellationToken = default) =>
        await _db.ApplicantPayments
            .AsNoTracking()
            .Where(payment => payment.ApplicantId == applicantId && payment.CaseReference == caseReference)
            .OrderByDescending(payment => payment.RecordedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public static ApplicantPaymentResponse ToResponse(ApplicantPayment payment) => new(
        payment.Id,
        payment.PaymentType,
        payment.PaymentReference,
        payment.PaidAt,
        payment.Amount,
        payment.Currency,
        payment.Status.ToString(),
        payment.CaseReference,
        payment.PackageCode,
        payment.PackageCost,
        ParseItems(payment.AdditionalChecksJson),
        payment.CheckCount,
        payment.Total,
        payment.RecordedAt,
        payment.RejectedAt,
        payment.RejectionReason);

    private string Actor() =>
        string.IsNullOrWhiteSpace(_currentUser.SubjectName) ? "applicant" : _currentUser.SubjectName;

    private static string? SerializeItems(IReadOnlyList<ApplicantPaymentCheckItem>? items) =>
        items is null || items.Count == 0 ? null : JsonSerializer.Serialize(items, EventSerializer.Options);

    private static IReadOnlyList<ApplicantPaymentCheckItem>? ParseItems(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<ApplicantPaymentCheckItem[]>(json, EventSerializer.Options);
}

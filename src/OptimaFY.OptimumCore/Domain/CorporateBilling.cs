namespace OptimaFY.OptimumCore.Domain;

/// <summary>How a corporate charge stands (roadmap item 19, slices 6-7).</summary>
public enum CorporateChargeStatus
{
    /// <summary>Paid out of the corporate's wallet at submission.</summary>
    PaidWallet,

    /// <summary>Paid by a payment reference the corporate supplied at submission.</summary>
    PaidOnSubmit,

    /// <summary>Recorded for month-end invoicing (the corporate's method is <c>monthly_invoice</c>).</summary>
    Unbilled,

    /// <summary>The submission is held until a payment reference is recorded.</summary>
    AwaitingPayment,

    /// <summary>Collected onto an invoice.</summary>
    Invoiced,

    /// <summary>Cancelled before it was ever paid or invoiced.</summary>
    Void,
}

public static class CorporateChargeStatuses
{
    public static string ToCode(CorporateChargeStatus status) => status switch
    {
        CorporateChargeStatus.PaidWallet => "paid_wallet",
        CorporateChargeStatus.PaidOnSubmit => "paid_on_submit",
        CorporateChargeStatus.Unbilled => "unbilled",
        CorporateChargeStatus.AwaitingPayment => "awaiting_payment",
        CorporateChargeStatus.Invoiced => "invoiced",
        CorporateChargeStatus.Void => "void",
        _ => status.ToString(),
    };
}

/// <summary>
/// One charge for a B2B submission (roadmap item 19, slice 6): the price of the case under the corporate's
/// payment method. A wallet charge is paid the moment the case is created, a monthly-invoice charge is
/// collected onto an invoice, and a pay-on-submit charge is held until its payment reference is recorded.
/// </summary>
public sealed class CorporateCharge
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CorporateId { get; private set; }

    public Guid? CaseId { get; private set; }

    public string? CaseReference { get; private set; }

    /// <summary>The corporate user who submitted the case this charge belongs to.</summary>
    public Guid? SubmittedByProId { get; private set; }

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public CorporateChargeStatus Status { get; private set; }

    public string? PaymentReference { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? PaidAt { get; private set; }

    /// <summary>The invoice that collected the charge (slice 7), null until invoiced.</summary>
    public Guid? InvoiceId { get; private set; }

    /// <summary>The held pay-on-submit submission this charge belongs to, null for the other methods.</summary>
    public Guid? PendingSubmissionId { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CorporateCharge Record(
        Guid corporateId,
        decimal amount,
        string currency,
        CorporateChargeStatus status,
        Guid? submittedByProId,
        DateTimeOffset now,
        Guid? caseId = null,
        string? caseReference = null,
        string? paymentReference = null,
        DateTimeOffset? paidAt = null,
        Guid? pendingSubmissionId = null) => new()
    {
        CorporateId = corporateId,
        CaseId = caseId,
        CaseReference = Blank(caseReference),
        SubmittedByProId = submittedByProId,
        Amount = Math.Abs(amount),
        Currency = CorporateWalletEntry.NormaliseCurrency(currency),
        Status = status,
        PaymentReference = Blank(paymentReference),
        CreatedAt = now,
        PaidAt = paidAt,
        PendingSubmissionId = pendingSubmissionId,
    };

    /// <summary>Links the charge to the case a held submission created once it was paid and released.</summary>
    public void AttachCase(Guid caseId, string caseReference)
    {
        CaseId = caseId;
        CaseReference = Blank(caseReference);
    }

    public void MarkPaid(CorporateChargeStatus status, string paymentReference, DateTimeOffset paidAt)
    {
        Status = status;
        PaymentReference = Blank(paymentReference);
        PaidAt = paidAt;
    }

    public void MarkInvoiced(Guid invoiceId, DateTimeOffset now)
    {
        Status = CorporateChargeStatus.Invoiced;
        InvoiceId = invoiceId;
    }

    public void MarkVoid() => Status = CorporateChargeStatus.Void;

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// A pay-on-submit submission held until its payment reference is recorded (roadmap item 19, slice 6): the
/// request payload is kept as JSON and nothing reaches CaseEngine while it is held. Releasing it runs the
/// same submission path as a wallet or invoice submission and stamps the original submitter on the case.
/// </summary>
public sealed class CorporatePendingSubmission
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CorporateId { get; private set; }

    public Guid SubmittedByProId { get; private set; }

    /// <summary>The <c>CorporateCaseSubmitRequest</c> as JSON - the payload kept while the submission is held.</summary>
    public string RequestJson { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? ReleasedAt { get; private set; }

    public Guid? CaseId { get; private set; }

    public string? CaseReference { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CorporatePendingSubmission Hold(
        Guid corporateId,
        Guid submittedByProId,
        string requestJson,
        decimal amount,
        string currency,
        DateTimeOffset now) => new()
    {
        CorporateId = corporateId,
        SubmittedByProId = submittedByProId,
        RequestJson = requestJson,
        Amount = Math.Abs(amount),
        Currency = CorporateWalletEntry.NormaliseCurrency(currency),
        CreatedAt = now,
    };

    public void Release(Guid caseId, string caseReference, DateTimeOffset now)
    {
        CaseId = caseId;
        CaseReference = caseReference;
        ReleasedAt = now;
    }
}

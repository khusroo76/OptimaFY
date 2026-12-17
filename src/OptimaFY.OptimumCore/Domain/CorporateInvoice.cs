namespace OptimaFY.OptimumCore.Domain;

/// <summary>Where a corporate invoice stands (roadmap item 19, slice 7). Records only - no PDF.</summary>
public enum CorporateInvoiceStatus
{
    Issued,
    Paid,
    Overdue,
    Void,
}

public static class CorporateInvoiceStatuses
{
    public static string ToCode(CorporateInvoiceStatus status) => status switch
    {
        CorporateInvoiceStatus.Issued => "issued",
        CorporateInvoiceStatus.Paid => "paid",
        CorporateInvoiceStatus.Overdue => "overdue",
        CorporateInvoiceStatus.Void => "void",
        _ => status.ToString(),
    };

    public static bool TryParse(string? value, out CorporateInvoiceStatus status)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "issued":
                status = CorporateInvoiceStatus.Issued;
                return true;
            case "paid":
                status = CorporateInvoiceStatus.Paid;
                return true;
            case "overdue":
                status = CorporateInvoiceStatus.Overdue;
                return true;
            case "void":
                status = CorporateInvoiceStatus.Void;
                return true;
            default:
                status = default;
                return false;
        }
    }
}

/// <summary>
/// The month-end invoice that collects a corporate's unbilled charges (roadmap item 19, slice 7). It is a
/// record: Finance generates it, marks it paid with the payment reference, and the portal reads it.
/// </summary>
public sealed class CorporateInvoice
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary><c>INV-MMYYYY-000001</c>, from the month-scoped counter.</summary>
    public string InvoiceNumber { get; private set; } = string.Empty;

    public Guid CorporateId { get; private set; }

    /// <summary>The billing period, <c>yyyy-MM</c>.</summary>
    public string Period { get; private set; } = string.Empty;

    public string Currency { get; private set; } = string.Empty;

    public decimal Total { get; private set; }

    public CorporateInvoiceStatus Status { get; private set; }

    public DateTimeOffset IssuedAt { get; private set; }

    public DateTimeOffset DueAt { get; private set; }

    public DateTimeOffset? PaidAt { get; private set; }

    public string? PaymentReference { get; private set; }

    public string? Notes { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CorporateInvoice Issue(
        string invoiceNumber,
        Guid corporateId,
        string period,
        string currency,
        decimal total,
        DateTimeOffset issuedAt,
        DateTimeOffset dueAt,
        string? notes = null) => new()
    {
        InvoiceNumber = invoiceNumber,
        CorporateId = corporateId,
        Period = period,
        Currency = CorporateWalletEntry.NormaliseCurrency(currency),
        Total = Math.Abs(total),
        Status = CorporateInvoiceStatus.Issued,
        IssuedAt = issuedAt,
        DueAt = dueAt,
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
    };

    public void MarkPaid(string? paymentReference, DateTimeOffset paidAt, string? notes = null)
    {
        Status = CorporateInvoiceStatus.Paid;
        PaymentReference = string.IsNullOrWhiteSpace(paymentReference) ? null : paymentReference.Trim();
        PaidAt = paidAt;

        if (!string.IsNullOrWhiteSpace(notes))
        {
            Notes = notes.Trim();
        }
    }

    public void MarkOverdue() => Status = CorporateInvoiceStatus.Overdue;

    public void MarkVoid() => Status = CorporateInvoiceStatus.Void;
}

/// <summary>One charge collected onto an invoice: its case reference, what it was for and its amount.</summary>
public sealed class CorporateInvoiceLine
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid InvoiceId { get; private set; }

    public Guid ChargeId { get; private set; }

    public string? CaseReference { get; private set; }

    public string Description { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    public static CorporateInvoiceLine For(
        Guid invoiceId,
        Guid chargeId,
        string? caseReference,
        string description,
        decimal amount) => new()
    {
        InvoiceId = invoiceId,
        ChargeId = chargeId,
        CaseReference = string.IsNullOrWhiteSpace(caseReference) ? null : caseReference.Trim(),
        Description = description,
        Amount = Math.Abs(amount),
    };
}

/// <summary>The month-scoped invoice number counter: <c>NextNumber</c> is the number the next invoice takes.</summary>
public sealed class CorporateInvoiceCounter
{
    public int Year { get; private set; }

    public int Month { get; private set; }

    public int NextNumber { get; private set; } = 1;

    public static CorporateInvoiceCounter Open(int year, int month) => new()
    {
        Year = year,
        Month = month,
        NextNumber = 1,
    };

    public int TakeNumber() => NextNumber++;
}

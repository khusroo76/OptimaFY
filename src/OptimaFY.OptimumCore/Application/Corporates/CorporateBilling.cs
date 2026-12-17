using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>The Finance dashboard: wallet, outstanding invoices and the month's spend (roadmap item 19, slice 7).</summary>
public sealed record CorporateBillingSummaryResponse(
    string? Currency,
    decimal WalletBalance,
    decimal TotalToppedUp,
    decimal TotalUsed,
    decimal RemainingCredit,
    decimal OutstandingTotal,
    int OutstandingInvoices,
    decimal MonthToDateSpend);

/// <summary>One charge on an invoice.</summary>
public sealed record CorporateInvoiceLineResponse(
    Guid ChargeId,
    string? CaseReference,
    string Description,
    decimal Amount)
{
    public static CorporateInvoiceLineResponse From(CorporateInvoiceLine line) => new(
        line.ChargeId, line.CaseReference, line.Description, line.Amount);
}

/// <summary>An invoice as the portal and the IMS read it; <c>Lines</c> is filled on the detail only.</summary>
public sealed record CorporateInvoiceResponse(
    Guid Id,
    string InvoiceNumber,
    Guid CorporateId,
    string Period,
    string Currency,
    decimal Total,
    string Status,
    DateTimeOffset IssuedAt,
    DateTimeOffset DueAt,
    DateTimeOffset? PaidAt,
    string? PaymentReference,
    string? Notes,
    IReadOnlyList<CorporateInvoiceLineResponse>? Lines)
{
    public static CorporateInvoiceResponse From(CorporateInvoice invoice, IReadOnlyList<CorporateInvoiceLine>? lines = null) => new(
        invoice.Id,
        invoice.InvoiceNumber,
        invoice.CorporateId,
        invoice.Period,
        invoice.Currency,
        invoice.Total,
        CorporateInvoiceStatuses.ToCode(invoice.Status),
        invoice.IssuedAt,
        invoice.DueAt,
        invoice.PaidAt,
        invoice.PaymentReference,
        invoice.Notes,
        lines?.Select(CorporateInvoiceLineResponse.From).ToArray());
}

/// <summary>The generation request: the period (<c>yyyy-MM</c>) to invoice, the current month when omitted.</summary>
public sealed record CorporateInvoiceGenerateRequest(string? Period = null);

/// <summary>Finance marking an invoice paid: the reference, when it was paid, and an optional note.</summary>
public sealed record CorporateInvoicePaymentRequest(
    string? PaymentReference = null,
    DateTimeOffset? PaidAt = null,
    string? Notes = null);

/// <summary>
/// The corporate's billing surface (roadmap item 19, slice 7): the Finance summary, the invoices read by the
/// portal (gate <c>view_billing</c>) and the invoice generation / payment the IMS triggers. Invoices are
/// records only - no PDF is produced.
/// </summary>
public sealed class CorporateBilling
{
    private readonly OptimumCoreDbContext _db;
    private readonly CorporateGate _gate;
    private readonly UserAuditLog _audit;
    private readonly ISystemClock _clock;

    public CorporateBilling(
        OptimumCoreDbContext db,
        CorporateGate gate,
        UserAuditLog audit,
        ISystemClock clock)
    {
        _db = db;
        _gate = gate;
        _audit = audit;
        _clock = clock;
    }

    /// <summary>The portal's billing summary (wallet, outstanding invoices and the month's spend).</summary>
    public async Task<Result<CorporateBillingSummaryResponse>> SummaryAsync(
        Guid proId,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, CorporatePermission.ViewBilling, cancellationToken);

        if (gate.IsFailure)
        {
            return Result<CorporateBillingSummaryResponse>.Fail(gate.Error!);
        }

        return Result<CorporateBillingSummaryResponse>.Ok(
            await ComposeSummaryAsync(gate.Value.Corporate.Id, cancellationToken));
    }

    /// <summary>The portal's invoice list; <c>status</c> filters issued / paid / overdue / void.</summary>
    public async Task<Result<PagedResponse<CorporateInvoiceResponse>>> ListInvoicesAsync(
        Guid proId,
        string? status,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, CorporatePermission.ViewBilling, cancellationToken);

        if (gate.IsFailure)
        {
            return Result<PagedResponse<CorporateInvoiceResponse>>.Fail(gate.Error!);
        }

        return await ListForCorporateAsync(gate.Value.Corporate.Id, status, page, cancellationToken);
    }

    /// <summary>One invoice with its lines, for the portal.</summary>
    public async Task<Result<CorporateInvoiceResponse>> GetInvoiceAsync(
        Guid proId,
        Guid invoiceId,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, CorporatePermission.ViewBilling, cancellationToken);

        if (gate.IsFailure)
        {
            return Result<CorporateInvoiceResponse>.Fail(gate.Error!);
        }

        return await GetForCorporateAsync(gate.Value.Corporate.Id, invoiceId, cancellationToken);
    }

    /// <summary>The IMS invoice list of one corporate.</summary>
    public async Task<Result<PagedResponse<CorporateInvoiceResponse>>> ListForImsAsync(
        Guid corporateId,
        string? status,
        PageRequest page,
        CancellationToken cancellationToken = default)
    {
        if (!await _db.Corporates.AnyAsync(item => item.Id == corporateId, cancellationToken))
        {
            return Result<PagedResponse<CorporateInvoiceResponse>>.Fail(
                ErrorCodes.CorporateNotFound, "No such corporate.");
        }

        return await ListForCorporateAsync(corporateId, status, page, cancellationToken);
    }

    /// <summary>One invoice with its lines, for the IMS.</summary>
    public async Task<Result<CorporateInvoiceResponse>> GetForImsAsync(
        Guid corporateId,
        Guid invoiceId,
        CancellationToken cancellationToken = default) =>
        await GetForCorporateAsync(corporateId, invoiceId, cancellationToken);

    /// <summary>
    /// Generates the invoice for a period (the current month when omitted): every <c>Unbilled</c> charge of
    /// the corporate created in that period becomes a line, the charges turn <c>Invoiced</c>, and a second
    /// run for the same period finds nothing left to bill. The number comes from the month-scoped counter.
    /// </summary>
    public async Task<Result<CorporateInvoiceResponse>> GenerateAsync(
        Guid corporateId,
        CorporateInvoiceGenerateRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!await _db.Corporates.AnyAsync(item => item.Id == corporateId, cancellationToken))
        {
            return Result<CorporateInvoiceResponse>.Fail(
                ErrorCodes.CorporateNotFound, "No such corporate.");
        }

        var now = _clock.UtcNow;
        var period = string.IsNullOrWhiteSpace(request.Period)
            ? now.ToString("yyyy-MM")
            : request.Period.Trim();

        if (!TryParsePeriod(period, out var start))
        {
            return Result<CorporateInvoiceResponse>.Fail(
                AppError.Validation("period", "Period must be in the form yyyy-MM."));
        }

        var end = start.AddMonths(1);

        var charges = await _db.CorporateCharges
            .Where(charge => charge.CorporateId == corporateId
                && charge.Status == CorporateChargeStatus.Unbilled
                && charge.InvoiceId == null
                && charge.CreatedAt >= start
                && charge.CreatedAt < end)
            .OrderBy(charge => charge.CreatedAt)
            .ToArrayAsync(cancellationToken);

        if (charges.Length == 0)
        {
            return Result<CorporateInvoiceResponse>.Fail(AppError.Validation(
                "period", $"There are no unbilled charges for {period}."));
        }

        var counter = await _db.CorporateInvoiceCounters
            .FirstOrDefaultAsync(row => row.Year == start.Year && row.Month == start.Month, cancellationToken);

        if (counter is null)
        {
            counter = CorporateInvoiceCounter.Open(start.Year, start.Month);
            _db.CorporateInvoiceCounters.Add(counter);
        }

        var number = counter.TakeNumber();
        var invoiceNumber = $"INV-{start:MMyyyy}-{number:D6}";
        var invoice = CorporateInvoice.Issue(
            invoiceNumber,
            corporateId,
            period,
            charges[0].Currency,
            charges.Sum(charge => charge.Amount),
            now,
            end.AddDays(14));

        var lines = charges
            .Select(charge => CorporateInvoiceLine.For(
                invoice.Id,
                charge.Id,
                charge.CaseReference,
                charge.CaseReference is null
                    ? "B2B submission"
                    : $"B2B submission {charge.CaseReference}",
                charge.Amount))
            .ToArray();

        foreach (var charge in charges)
        {
            charge.MarkInvoiced(invoice.Id, now);
        }

        _db.CorporateInvoices.Add(invoice);
        _db.CorporateInvoiceLines.AddRange(lines);

        _audit.Record(
            UserAuditActions.CorporateInvoiceIssued,
            AuditEntityTypes.Corporate,
            corporateId,
            $"Invoice {invoiceNumber} issued for {period}: {invoice.Total:0.00} {invoice.Currency}, {lines.Length} charge(s).");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CorporateInvoiceResponse>.Ok(CorporateInvoiceResponse.From(invoice, lines));
    }

    /// <summary>Finance marks an invoice paid: the status turns <c>paid</c> with the reference and the date.</summary>
    public async Task<Result<CorporateInvoiceResponse>> PayAsync(
        Guid corporateId,
        Guid invoiceId,
        CorporateInvoicePaymentRequest request,
        CancellationToken cancellationToken = default)
    {
        var invoice = await _db.CorporateInvoices.FirstOrDefaultAsync(
            item => item.Id == invoiceId && item.CorporateId == corporateId, cancellationToken);

        if (invoice is null)
        {
            return Result<CorporateInvoiceResponse>.Fail(ErrorCodes.NotFound, "No such invoice.");
        }

        if (invoice.Status == CorporateInvoiceStatus.Paid)
        {
            return Result<CorporateInvoiceResponse>.Fail(
                AppError.Validation("invoice", "This invoice is already paid."));
        }

        var now = _clock.UtcNow;

        if (request.PaidAt is { } paidAt && paidAt > now)
        {
            return Result<CorporateInvoiceResponse>.Fail(
                AppError.Validation("paidAt", "The payment date cannot be in the future."));
        }

        invoice.MarkPaid(request.PaymentReference, request.PaidAt ?? now, request.Notes);

        _audit.Record(
            UserAuditActions.CorporateInvoicePaid,
            AuditEntityTypes.Corporate,
            corporateId,
            $"Invoice {invoice.InvoiceNumber} marked paid"
            + (invoice.PaymentReference is null ? "." : $" ({invoice.PaymentReference})."));

        await _db.SaveChangesAsync(cancellationToken);

        var lines = await _db.CorporateInvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == invoice.Id)
            .OrderBy(line => line.Amount)
            .ToArrayAsync(cancellationToken);

        return Result<CorporateInvoiceResponse>.Ok(CorporateInvoiceResponse.From(invoice, lines));
    }

    private async Task<CorporateBillingSummaryResponse> ComposeSummaryAsync(
        Guid corporateId,
        CancellationToken cancellationToken)
    {
        var entries = await _db.CorporateWalletEntries.AsNoTracking()
            .Where(entry => entry.CorporateId == corporateId)
            .Select(entry => new { entry.SignedAmount, entry.Currency })
            .ToArrayAsync(cancellationToken);

        var currency = entries.Select(entry => entry.Currency).FirstOrDefault();
        var balance = entries.Sum(entry => entry.SignedAmount);
        var toppedUp = entries.Where(entry => entry.SignedAmount > 0).Sum(entry => entry.SignedAmount);
        var used = -entries.Where(entry => entry.SignedAmount < 0).Sum(entry => entry.SignedAmount);

        var outstanding = await _db.CorporateInvoices.AsNoTracking()
            .Where(invoice => invoice.CorporateId == corporateId
                && (invoice.Status == CorporateInvoiceStatus.Issued
                    || invoice.Status == CorporateInvoiceStatus.Overdue))
            .Select(invoice => invoice.Total)
            .ToArrayAsync(cancellationToken);

        var now = _clock.UtcNow;
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);

        var monthSpend = await _db.CorporateCharges.AsNoTracking()
            .Where(charge => charge.CorporateId == corporateId
                && charge.Status != CorporateChargeStatus.Void
                && charge.CreatedAt >= monthStart)
            .Select(charge => charge.Amount)
            .ToArrayAsync(cancellationToken);

        return new CorporateBillingSummaryResponse(
            currency,
            balance,
            toppedUp,
            used,
            balance,
            outstanding.Sum(),
            outstanding.Length,
            monthSpend.Sum());
    }

    private async Task<Result<PagedResponse<CorporateInvoiceResponse>>> ListForCorporateAsync(
        Guid corporateId,
        string? status,
        PageRequest page,
        CancellationToken cancellationToken)
    {
        var invoices = _db.CorporateInvoices.AsNoTracking()
            .Where(invoice => invoice.CorporateId == corporateId);

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!CorporateInvoiceStatuses.TryParse(status, out var parsed))
            {
                return Result<PagedResponse<CorporateInvoiceResponse>>.Fail(AppError.Validation(
                    "status", "Status must be issued, paid, overdue or void."));
            }

            invoices = invoices.Where(invoice => invoice.Status == parsed);
        }

        var total = await invoices.CountAsync(cancellationToken);
        var pageNumber = page.Page < 1 ? 1 : page.Page;
        var pageSize = page.PageSize is < 1 or > 200 ? 25 : page.PageSize;

        var rows = await invoices
            .OrderByDescending(invoice => invoice.IssuedAt)
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToArrayAsync(cancellationToken);

        return Result<PagedResponse<CorporateInvoiceResponse>>.Ok(new PagedResponse<CorporateInvoiceResponse>(
            rows.Select(invoice => CorporateInvoiceResponse.From(invoice)).ToArray(),
            pageNumber,
            pageSize,
            total));
    }

    private async Task<Result<CorporateInvoiceResponse>> GetForCorporateAsync(
        Guid corporateId,
        Guid invoiceId,
        CancellationToken cancellationToken)
    {
        var invoice = await _db.CorporateInvoices.AsNoTracking()
            .FirstOrDefaultAsync(item => item.Id == invoiceId && item.CorporateId == corporateId, cancellationToken);

        if (invoice is null)
        {
            return Result<CorporateInvoiceResponse>.Fail(ErrorCodes.NotFound, "No such invoice.");
        }

        var lines = await _db.CorporateInvoiceLines.AsNoTracking()
            .Where(line => line.InvoiceId == invoice.Id)
            .ToArrayAsync(cancellationToken);

        return Result<CorporateInvoiceResponse>.Ok(CorporateInvoiceResponse.From(invoice, lines));
    }

    private static bool TryParsePeriod(string period, out DateTimeOffset start)
    {
        start = default;

        var parts = period.Split('-');

        if (parts.Length != 2
            || !int.TryParse(parts[0], out var year)
            || !int.TryParse(parts[1], out var month)
            || month is < 1 or > 12
            || year is < 2000 or > 9999)
        {
            return false;
        }

        start = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
        return true;
    }
}

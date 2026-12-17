using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Corporates;

public sealed class CorporateInvoiceOptions
{
    public const string SectionName = "CorporateInvoices";

    public bool Enabled { get; set; } = true;

    public int IntervalMinutes { get; set; } = 60;

    /// <summary>
    /// The day of the UTC month from which the previous month is billed (1 = the 1st). Clamped to 1-28 so
    /// every month has the day.
    /// </summary>
    public int IssueDay { get; set; } = 1;
}

public sealed record CorporateInvoiceRunResult(int Issued, IReadOnlyList<string> InvoiceNumbers);

/// <summary>
/// The monthly invoice sweep (roadmap item 19, slice 11): on or after <see cref="CorporateInvoiceOptions.IssueDay"/>
/// every Active <c>monthly_invoice</c> corporate that still has <c>Unbilled</c> charges from the previous UTC
/// month is invoiced for that month through the same generation Finance triggers by hand. Running it twice
/// bills nothing the second time - the first run turns the charges <c>Invoiced</c> - so a missed or repeated
/// tick is harmless.
/// </summary>
public sealed class CorporateInvoiceSchedulerJob
{
    private readonly OptimumCoreDbContext _db;
    private readonly CorporateBilling _billing;
    private readonly ISystemClock _clock;
    private readonly CorporateInvoiceOptions _options;

    public CorporateInvoiceSchedulerJob(
        OptimumCoreDbContext db,
        CorporateBilling billing,
        ISystemClock clock,
        IOptions<CorporateInvoiceOptions> options)
    {
        _db = db;
        _billing = billing;
        _clock = clock;
        _options = options.Value;
    }

    public async Task<CorporateInvoiceRunResult> RunAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled)
        {
            return new CorporateInvoiceRunResult(0, []);
        }

        var now = _clock.UtcNow;

        if (now.Day < Math.Clamp(_options.IssueDay, 1, 28))
        {
            return new CorporateInvoiceRunResult(0, []);
        }

        var periodStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(-1);
        var periodEnd = periodStart.AddMonths(1);
        var period = periodStart.ToString("yyyy-MM", CultureInfo.InvariantCulture);

        var corporateIds = await _db.Corporates
            .AsNoTracking()
            .Where(corporate => corporate.ReviewStatus == CorporateReviewStatus.Active
                && corporate.PaymentMethod == CorporatePaymentMethod.MonthlyInvoice)
            .Select(corporate => corporate.Id)
            .ToArrayAsync(cancellationToken);

        var issued = new List<string>();

        foreach (var corporateId in corporateIds)
        {
            var due = await _db.CorporateCharges
                .AsNoTracking()
                .AnyAsync(charge => charge.CorporateId == corporateId
                    && charge.Status == CorporateChargeStatus.Unbilled
                    && charge.InvoiceId == null
                    && charge.CreatedAt >= periodStart
                    && charge.CreatedAt < periodEnd, cancellationToken);

            if (!due)
            {
                continue;
            }

            var generated = await _billing.GenerateAsync(
                corporateId, new CorporateInvoiceGenerateRequest(period), cancellationToken);

            // A second runner having billed the period in the meantime is the one benign failure: the
            // charges are already Invoiced and the predicate above finds them on the next tick.
            if (generated.IsSuccess)
            {
                issued.Add(generated.Value.InvoiceNumber);
            }
        }

        return new CorporateInvoiceRunResult(issued.Count, issued);
    }
}

/// <summary>Runs <see cref="CorporateInvoiceSchedulerJob"/> on the configured interval.</summary>
public sealed class CorporateInvoiceSchedulerHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly CorporateInvoiceOptions _options;
    private readonly ILogger<CorporateInvoiceSchedulerHostedService> _logger;

    public CorporateInvoiceSchedulerHostedService(
        IServiceScopeFactory scopes,
        IOptions<CorporateInvoiceOptions> options,
        ILogger<CorporateInvoiceSchedulerHostedService> logger)
    {
        _scopes = scopes;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, _options.IntervalMinutes)));

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }

                await using var scope = _scopes.CreateAsyncScope();
                var job = scope.ServiceProvider.GetRequiredService<CorporateInvoiceSchedulerJob>();
                var result = await job.RunAsync(stoppingToken);

                if (result.Issued > 0)
                {
                    _logger.LogInformation("Issued {Count} corporate invoices", result.Issued);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(exception, "Corporate invoice sweep failed; retrying on the next tick");
            }
        }
    }
}

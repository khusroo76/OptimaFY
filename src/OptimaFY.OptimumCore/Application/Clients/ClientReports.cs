using Microsoft.EntityFrameworkCore;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>
/// The onboarding dashboard counters. They are computed from one grouped query rather than stored, so a
/// counter can never disagree with the record it counts.
/// </summary>
public sealed record OnboardingReportResponse(
    int Draft,
    int Submitted,
    int Rejected,
    int Approved,
    int Published,
    int Total,
    int AwaitingReview,
    int LiveWithUnpublishedChanges,
    int ActivePackages,
    int PricedCurrencies);

/// <summary>The read side of the onboarding dashboard (<c>clients.reports.read</c>).</summary>
public sealed class ClientReports
{
    private readonly OptimumCoreDbContext _db;

    public ClientReports(OptimumCoreDbContext db) => _db = db;

    public async Task<OnboardingReportResponse> OverviewAsync(CancellationToken cancellationToken = default)
    {
        var counts = await _db.Clients.AsNoTracking()
            .GroupBy(client => client.OnboardingStatus)
            .Select(group => new { Status = group.Key, Count = group.Count() })
            .ToDictionaryAsync(row => row.Status, row => row.Count, cancellationToken);

        var liveWithChanges = await _db.Clients.AsNoTracking()
            .CountAsync(client => client.OnboardingStatus == ClientOnboardingStatus.Published
                && client.ConfigurationVersion != client.PublishedVersion, cancellationToken);

        var activePackages = await _db.ClientCheckPackages.AsNoTracking()
            .CountAsync(package => package.Status == ConfigurationStatus.Active, cancellationToken);

        var pricedCurrencies = await _db.ClientPackagePrices.AsNoTracking()
            .Select(price => price.CurrencyCode)
            .Distinct()
            .CountAsync(cancellationToken);

        int Count(ClientOnboardingStatus status) => counts.GetValueOrDefault(status);

        return new OnboardingReportResponse(
            Count(ClientOnboardingStatus.Draft),
            Count(ClientOnboardingStatus.Submitted),
            Count(ClientOnboardingStatus.Rejected),
            Count(ClientOnboardingStatus.Approved),
            Count(ClientOnboardingStatus.Published),
            counts.Values.Sum(),
            Count(ClientOnboardingStatus.Submitted),
            liveWithChanges,
            activePackages,
            pricedCurrencies);
    }
}

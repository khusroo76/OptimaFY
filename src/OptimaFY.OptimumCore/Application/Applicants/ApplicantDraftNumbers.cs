using Microsoft.EntityFrameworkCore;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// The draft reference generator: <c>DRF-MMYYYY-{SHORT}-000001</c>, from the same year-scoped counter
/// shape as case references (reset on 1 January, customer short name from <c>Client.ClientCode</c>).
/// A lost concurrency race is retried against the fresh row.
/// </summary>
public static class ApplicantDraftNumbers
{
    public const string Prefix = "DRF-";

    public static async Task<string> NextAsync(
        OptimumCoreDbContext db,
        DateTimeOffset now,
        string customerCode,
        CancellationToken cancellationToken = default)
    {
        var shortName = string.IsNullOrWhiteSpace(customerCode)
            ? "GEN"
            : customerCode.Trim().ToUpperInvariant();

        var prefix = $"{Prefix}{now:MMyyyy}-{shortName}-";

        const int maxAttempts = 5;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var counter = await db.ApplicantDraftCounters
                    .FirstOrDefaultAsync(row => row.Year == now.Year, cancellationToken);

                if (counter is null)
                {
                    counter = ApplicantDraftCounter.Open(now.Year, now);
                    counter.Advance(now);
                    db.ApplicantDraftCounters.Add(counter);
                }
                else
                {
                    counter.Advance(now);
                }

                await db.SaveChangesAsync(cancellationToken);

                return prefix + counter.LastNumber.ToString("D6");
            }
            catch (Exception exception) when (
                attempt < maxAttempts && exception is DbUpdateException or DbUpdateConcurrencyException)
            {
                db.ChangeTracker.Clear();
                await Task.Delay(20 * attempt, cancellationToken);
            }
        }
    }
}

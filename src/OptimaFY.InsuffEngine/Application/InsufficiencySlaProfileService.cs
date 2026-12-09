using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Time;
using OptimaFY.InsuffEngine.Domain;
using OptimaFY.InsuffEngine.Persistence;

namespace OptimaFY.InsuffEngine.Application;

/// <summary>
/// Reads and writes the per-customer agreements and answers the only question the clock asks:
/// "which service level applies to this customer?". A customer without a profile runs on the house
/// default from the <c>Insufficiency</c> configuration section, so nothing ever fails for a missing row.
/// </summary>
public sealed class InsufficiencySlaProfileService
{
    public const int MaxCustomerIdLength = 64;

    private readonly InsuffDbContext _db;
    private readonly ISystemClock _clock;
    private readonly InsufficiencyOptions _options;
    private readonly ITatAgreementSource _agreements;

    public InsufficiencySlaProfileService(
        InsuffDbContext db,
        ISystemClock clock,
        IOptions<InsufficiencyOptions> options,
        ITatAgreementSource agreements)
    {
        _db = db;
        _clock = clock;
        _options = options.Value;
        _agreements = agreements;
    }

    public InsufficiencySlaPolicy DefaultPolicy => _options.DefaultPolicy;

    /// <summary>
    /// Resolves the agreement for a customer. Order matters and is deliberate:
    /// <list type="number">
    /// <item>the TAT agreement the key account manager authored in OptimumCore - the system of record;</item>
    /// <item>the local operator profile, for a customer whose contract is maintained here;</item>
    /// <item>the house default, so nothing ever fails for a missing row.</item>
    /// </list>
    /// Reading the same document the case clocks read is what stops one insufficiency from being red here and
    /// purple in the SLA screen.
    /// </summary>
    public async Task<InsufficiencySlaPolicy> ResolveAsync(
        string? customerId,
        CancellationToken cancellationToken = default)
    {
        var key = InsufficiencySlaPolicy.NormalizeCustomerId(customerId);

        if (key.Length == 0)
        {
            return _options.DefaultPolicy;
        }

        var tat = await _agreements.TryResolveAsync(key, cancellationToken);

        if (tat is not null)
        {
            return InsufficiencySlaPolicy.FromTat(tat, key);
        }

        var profile = await _db.SlaProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.CustomerId == key && item.IsActive, cancellationToken);

        return profile is null
            ? _options.DefaultPolicy with { CustomerId = key }
            : profile.ToPolicy();
    }

    public async Task<IReadOnlyList<InsufficiencySlaProfileResponse>> ListAsync(
        bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        var profiles = await _db.SlaProfiles
            .AsNoTracking()
            .Where(item => includeInactive || item.IsActive)
            .OrderBy(item => item.CustomerId)
            .ToArrayAsync(cancellationToken);

        return profiles.Select(InsufficiencySlaProfileResponse.From).ToArray();
    }

    public async Task<Result<InsufficiencySlaProfileResponse>> GetAsync(
        string customerId,
        CancellationToken cancellationToken = default)
    {
        var key = InsufficiencySlaPolicy.NormalizeCustomerId(customerId);

        var profile = await _db.SlaProfiles
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.CustomerId == key, cancellationToken);

        return profile is null
            ? Result<InsufficiencySlaProfileResponse>.Fail(ErrorCodes.SlaProfileNotFound,
                $"No service level agreement exists for customer '{key}'.")
            : Result<InsufficiencySlaProfileResponse>.Ok(InsufficiencySlaProfileResponse.From(profile));
    }

    /// <summary>Creates or replaces the agreement for the customer in the route.</summary>
    public async Task<Result<InsufficiencySlaProfileResponse>> UpsertAsync(
        string customerId,
        InsufficiencySlaProfileInput input,
        CancellationToken cancellationToken = default)
    {
        var key = InsufficiencySlaPolicy.NormalizeCustomerId(customerId);

        if (key.Length == 0)
        {
            return Result<InsufficiencySlaProfileResponse>.Fail(ErrorCodes.ValidationFailed,
                "A customer key is required.");
        }

        if (key.Length > MaxCustomerIdLength)
        {
            return Result<InsufficiencySlaProfileResponse>.Fail(ErrorCodes.ValidationFailed,
                $"A customer key cannot be longer than {MaxCustomerIdLength} characters.");
        }

        var policy = input.ToPolicy(key);
        var invalid = policy.Validate();

        if (invalid is not null)
        {
            return Result<InsufficiencySlaProfileResponse>.Fail(ErrorCodes.SlaProfileInvalid, invalid);
        }

        var now = _clock.UtcNow;

        var profile = await _db.SlaProfiles
            .FirstOrDefaultAsync(item => item.CustomerId == key, cancellationToken);

        if (profile is null)
        {
            profile = InsufficiencySlaProfile.Create(policy, now);
            _db.SlaProfiles.Add(profile);
        }
        else
        {
            profile.Update(policy, now);
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencySlaProfileResponse>.Ok(InsufficiencySlaProfileResponse.From(profile));
    }

    /// <summary>
    /// Deactivates an agreement. Insufficiencies raised earlier keep their snapshot: a contract change
    /// never rewrites a deadline that the applicant has already been told about.
    /// </summary>
    public async Task<Result<InsufficiencySlaProfileResponse>> DeactivateAsync(
        string customerId,
        CancellationToken cancellationToken = default)
    {
        var key = InsufficiencySlaPolicy.NormalizeCustomerId(customerId);

        var profile = await _db.SlaProfiles
            .FirstOrDefaultAsync(item => item.CustomerId == key, cancellationToken);

        if (profile is null)
        {
            return Result<InsufficiencySlaProfileResponse>.Fail(ErrorCodes.SlaProfileNotFound,
                $"No service level agreement exists for customer '{key}'.");
        }

        profile.Deactivate(_clock.UtcNow);
        await _db.SaveChangesAsync(cancellationToken);

        return Result<InsufficiencySlaProfileResponse>.Ok(InsufficiencySlaProfileResponse.From(profile));
    }
}

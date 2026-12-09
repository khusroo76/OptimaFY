using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Lookups;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The currency-rate history: append-only, and resolved as "the newest rate effective on or before the date" -
/// never "the newest rate typed". A price quoted last month must keep the rate the market had then.
/// </summary>
public sealed class CurrencyRateTests
{
    private static readonly DateTimeOffset January = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset March = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

    private static async Task<OptimumCoreHarness> PricedAsync()
    {
        var harness = await OptimumCoreHarness.CreateAsync();
        await harness.SeedLookupsAsync();

        return harness;
    }

    [Fact]
    public async Task A_rate_resolves_as_the_one_in_force_on_a_date()
    {
        await using var harness = await PricedAsync();

        foreach (var (effectiveFrom, rate) in new[] { (January, 3.75m), (March, 3.8m) })
        {
            var recorded = await harness.WriteAsync(services => services
                .GetRequiredService<CurrencyRateAdmin>()
                .RecordAsync("SAR", new RecordCurrencyRateRequest("USD", rate, effectiveFrom)));

            Assert.True(recorded.IsSuccess, recorded.Error?.Message);
        }

        var february = await harness.ReadAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .FindAsOfAsync("SAR", "USD", new DateTimeOffset(2026, 2, 15, 0, 0, 0, TimeSpan.Zero)));

        Assert.True(february.IsSuccess, february.Error?.Message);
        Assert.Equal(3.75m, february.Value.Rate);

        var april = await harness.ReadAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .FindAsOfAsync("SAR", "USD", new DateTimeOffset(2026, 4, 15, 0, 0, 0, TimeSpan.Zero)));

        Assert.True(april.IsSuccess, april.Error?.Message);
        Assert.Equal(3.8m, april.Value.Rate);
    }

    [Fact]
    public async Task A_rate_before_the_first_recorded_date_is_a_miss_not_a_guess()
    {
        await using var harness = await PricedAsync();

        await harness.WriteAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .RecordAsync("SAR", new RecordCurrencyRateRequest("USD", 3.75m, March)));

        var tooEarly = await harness.ReadAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .FindAsOfAsync("SAR", "USD", January));

        Assert.True(tooEarly.IsFailure);
        Assert.Equal(ErrorCodes.CurrencyRateMissing, tooEarly.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(tooEarly.Error.Code));
    }

    [Fact]
    public async Task The_same_currency_base_and_effective_moment_is_a_conflict()
    {
        await using var harness = await PricedAsync();

        var request = new RecordCurrencyRateRequest("USD", 3.75m, January);

        var first = await harness.WriteAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .RecordAsync("SAR", request));

        Assert.True(first.IsSuccess, first.Error?.Message);

        var second = await harness.WriteAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .RecordAsync("SAR", request));

        Assert.True(second.IsFailure);
        Assert.Equal(ErrorCodes.CurrencyRateExists, second.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(second.Error.Code));
    }

    [Fact]
    public async Task A_rate_for_an_unknown_currency_is_refused()
    {
        await using var harness = await PricedAsync();

        var recorded = await harness.WriteAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .RecordAsync("XXX", new RecordCurrencyRateRequest("USD", 1m, January)));

        Assert.True(recorded.IsFailure);
        Assert.Equal(ErrorCodes.CurrencyNotFound, recorded.Error!.Code);
        Assert.Equal(404, ErrorCodes.ToStatusCode(recorded.Error.Code));
    }

    [Fact]
    public async Task A_snapshot_freezes_the_currency_and_the_rate_in_force()
    {
        await using var harness = await PricedAsync();

        await harness.WriteAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .RecordAsync("SAR", new RecordCurrencyRateRequest("USD", 3.75m, January)));

        var snapshot = await harness.ReadAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .SnapshotAsync("SAR", "USD", March));

        Assert.Equal("SAR", snapshot.Code);
        Assert.Equal("Saudi Riyal", snapshot.LabelEn);
        Assert.Equal(2, snapshot.DecimalPlaces);
        Assert.Equal(3.75m, snapshot.RateToBase);
        Assert.Equal(January, snapshot.RateEffectiveFrom);
        Assert.Equal(OptimumCoreHarness.Now, snapshot.CapturedAt);

        // A missing rate is tolerated: the price is still a price, it simply carries no conversion figure.
        var unrated = await harness.ReadAsync(services => services
            .GetRequiredService<CurrencyRateAdmin>()
            .SnapshotAsync("SAR", "EUR", March));

        Assert.Null(unrated.RateToBase);
        Assert.Null(unrated.RateEffectiveFrom);
    }
}

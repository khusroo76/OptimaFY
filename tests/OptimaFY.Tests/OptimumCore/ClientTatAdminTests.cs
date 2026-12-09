using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Insufficiency;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The TAT agreement is a client configuration document the key account manager authors: it versions the
/// client, it leaves an audit line, and both the case clocks and the insufficiency clock read the same bytes.
/// These tests pin those properties.
/// </summary>
public sealed class ClientTatAdminTests
{
    private static TatAgreement Agreement() => new()
    {
        Name = "ACME 2026",
        CaseClock = TatClockRule.CaseDefault with
        {
            Unit = TatUnit.WorkingDays,
            Target = 4,
            Thresholds = new SlaThresholds(1, 2, 3, 4),
            Week = WorkingWeek.SundayToThursday,
            PauseStages = [CaseStage.Pending],
        },
        InsufficiencyClock = TatClockRule.InsufficiencyDefault with
        {
            Unit = TatUnit.WorkingDays,
            Target = 10,
            Thresholds = new SlaThresholds(3, 5, 7, 10),
            PauseStages = [CaseStage.UnderReview],
        },
        InsufficiencyAttempts = 4,
        AttemptDelaysDays = [1, 2, 2, 2],
        FollowUpChannels = "email,call,call,sms",
        ConfigurationVersion = 0,
    };

    [Fact]
    public async Task The_agreement_is_authored_against_the_client_and_versions_it()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("ACME");

        var saved = await harness.WriteAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().UpsertAsync(client.Id, Agreement()));

        Assert.True(saved.IsSuccess, saved.Error?.Message);
        Assert.False(saved.Value.IsDefault);
        Assert.Equal("ACME", saved.Value.ClientCode);
        Assert.Equal(1, saved.Value.ConfigurationVersion);
        Assert.Equal(TatUnit.WorkingDays, saved.Value.CaseClock.Unit);
        Assert.Equal("sunday,monday,tuesday,wednesday,thursday", saved.Value.CaseClock.WorkingWeek);
        Assert.Equal(4, saved.Value.InsufficiencyAttempts);
        Assert.Equal([1, 2, 2, 2], saved.Value.AttemptDelaysDays);
        Assert.NotEqual(0, saved.Value.Fingerprint?.Length ?? 0);

        // The client moved on with it: a configuration change bumps the version a review is taken on.
        var reloaded = await harness.ReadAsync(async services =>
            await services.GetRequiredService<OptimumCoreDbContext>().Clients.SingleAsync(row => row.Id == client.Id));

        Assert.Equal(1, reloaded.ConfigurationVersion);
    }

    [Fact]
    public async Task Editing_the_tat_takes_a_submitted_client_back_to_draft()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(async services =>
        {
            var db = services.GetRequiredService<OptimumCoreDbContext>();
            var row = await db.Clients.SingleAsync(entity => entity.Id == client.Id);

            row.Submit(OptimumCoreHarness.Now);
            await db.SaveChangesAsync();
        });

        await harness.WriteAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().UpsertAsync(client.Id, Agreement()));

        var after = await harness.ReadAsync(async services =>
            await services.GetRequiredService<OptimumCoreDbContext>().Clients.SingleAsync(row => row.Id == client.Id));

        // The approval covered the version that was reviewed, not the TAT that replaced it.
        Assert.Equal(ClientOnboardingStatus.Draft, after.OnboardingStatus);
        Assert.Null(after.SubmittedAt);
    }

    [Fact]
    public async Task An_agreement_whose_plan_outlives_its_window_is_refused()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("ACME");

        var invalid = await harness.WriteAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().UpsertAsync(client.Id, Agreement() with
            {
                InsufficiencyClock = Agreement().InsufficiencyClock with { Target = 5 },
            }));

        Assert.True(invalid.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, invalid.Error?.Code);
        Assert.Contains("follow-up plan", invalid.Error!.Message);

        // Nothing was written, so the client is still on version 0.
        var reloaded = await harness.ReadAsync(async services =>
            await services.GetRequiredService<OptimumCoreDbContext>().Clients.SingleAsync(row => row.Id == client.Id));

        Assert.Equal(0, reloaded.ConfigurationVersion);
    }

    [Fact]
    public async Task The_clocks_read_the_document_the_manager_authored()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().UpsertAsync(client.Id, Agreement()));

        var resolved = await harness.ReadAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().ResolveAsync(" acme "));

        Assert.True(resolved.IsSuccess, resolved.Error?.Message);
        Assert.Equal("ACME", resolved.Value.CustomerId);
        Assert.Equal(10, resolved.Value.InsufficiencyClock.Target);
        Assert.Equal(TatUnit.WorkingDays, resolved.Value.InsufficiencyClock.Unit);

        // And the insufficiency engine derives its policy from exactly those numbers.
        var policy = InsufficiencySlaPolicy.FromTat(resolved.Value);

        Assert.Equal(10, policy.ResponseWindowWorkingDays);
        Assert.Equal(4, policy.AttemptCount);
        Assert.Equal("acme", policy.CustomerId);
        Assert.Null(policy.Validate());
    }

    [Fact]
    public async Task A_client_without_an_agreement_reports_the_house_baseline()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("BETA");

        var read = await harness.ReadAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().GetAsync(client.Id));

        Assert.True(read.IsSuccess, read.Error?.Message);
        Assert.True(read.Value.IsDefault);
        Assert.Null(read.Value.Fingerprint);

        var resolved = await harness.ReadAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().ResolveAsync("BETA"));

        Assert.True(resolved.IsSuccess, resolved.Error?.Message);
        Assert.Equal(21, resolved.Value.InsufficiencyClock.Target);
        Assert.Equal("BETA", resolved.Value.CustomerId);
    }

    [Fact]
    public async Task Withdrawing_the_agreement_leaves_an_audit_line_and_restores_the_baseline()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().UpsertAsync(client.Id, Agreement()));

        var withdrawn = await harness.WriteAsync(services =>
            services.GetRequiredService<ClientTatAdmin>().ResetAsync(client.Id));

        Assert.True(withdrawn.IsSuccess, withdrawn.Error?.Message);
        Assert.True(withdrawn.Value.IsDefault);

        var audit = await harness.ReadAsync(async services =>
            await services.GetRequiredService<OptimumCoreDbContext>().ClientAudit
                .Where(entry => entry.ClientId == client.Id)
                .Select(entry => entry.Action)
                .ToArrayAsync());

        Assert.Contains(ClientAuditActions.TatUpdated, audit);
        Assert.Contains(ClientAuditActions.TatReset, audit);
    }
}

using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.OptimumCore.Application.Lookups;
using OptimaFY.OptimumCore.Domain;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// The reference and master data module: the administrator maintains the sets, and a row something already holds
/// may be deactivated but never deleted. Both halves of the module - the typed masters and the flat sets - answer
/// in one shape, so the same rules are asserted for both.
/// </summary>
public sealed class ReferenceDataAdminTests
{
    [Fact]
    public async Task The_module_lists_every_set_with_what_it_holds()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        await harness.SeedLookupsAsync();
        await harness.SeedReferenceDataAsync();

        var sets = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .ListSetsAsync());

        Assert.True(sets.IsSuccess, sets.Error?.Message);
        Assert.Equal(ReferenceDataSets.All.Length, sets.Value.Count);

        var documentTypes = sets.Value.Single(set => set.Code == ReferenceDataSets.DocumentTypes);
        Assert.Equal(ReferenceDataSeed.DocumentTypes.Length, documentTypes.TotalItems);
        Assert.Equal(ReferenceDataSeed.DocumentTypes.Length, documentTypes.ActiveItems);
        Assert.True(documentTypes.AllowsDelete);
        Assert.False(documentTypes.IsTyped);

        var currencies = sets.Value.Single(set => set.Code == ReferenceDataSets.Currencies);
        Assert.True(currencies.IsTyped);
        Assert.False(currencies.AllowsDelete);
        Assert.True(currencies.TotalItems > 0);
    }

    [Fact]
    public async Task An_unknown_set_is_answered_with_lookup_set_unknown()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var listed = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .ListItemsAsync("shoe-sizes", includeInactive: true));

        Assert.True(listed.IsFailure);
        Assert.Equal(ErrorCodes.LookupSetUnknown, listed.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(listed.Error.Code));
    }

    [Fact]
    public async Task A_row_is_created_with_its_order_and_a_duplicate_code_is_a_conflict()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await harness.SeedReferenceDataAsync();

        var created = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .CreateItemAsync(
                ReferenceDataSets.Genders,
                new CreateReferenceDataItemRequest("UNSPECIFIED", "Unspecified", "غير محدد", DisplayOrder: 90)));

        Assert.True(created.IsSuccess, created.Error?.Message);
        Assert.Equal("UNSPECIFIED", created.Value.Code);
        Assert.Equal(90, created.Value.DisplayOrder);
        Assert.True(created.Value.IsActive);

        var duplicate = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .CreateItemAsync(
                ReferenceDataSets.Genders,
                new CreateReferenceDataItemRequest("unspecified", "Again")));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.LookupItemExists, duplicate.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(duplicate.Error.Code));
    }

    [Fact]
    public async Task The_items_of_a_set_come_back_in_picker_order()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await harness.SeedReferenceDataAsync();

        var items = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .ListItemsAsync(ReferenceDataSets.MaritalStatuses, includeInactive: false));

        Assert.True(items.IsSuccess, items.Error?.Message);
        Assert.Equal(
            ReferenceDataSeed.MaritalStatuses.Select(row => row.Code).ToArray(),
            items.Value.Select(item => item.Code).ToArray());
    }

    [Fact]
    public async Task Seeding_only_inserts_what_is_missing_so_an_edit_survives_a_restart()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();

        var first = await harness.SeedReferenceDataAsync();

        Assert.Equal(
            ReferenceDataSeed.DocumentTypes.Length + ReferenceDataSeed.IdentityDocumentTypes.Length
            + ReferenceDataSeed.Genders.Length
            + ReferenceDataSeed.MaritalStatuses.Length + ReferenceDataSeed.Languages.Length,
            first);

        var renamed = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .UpdateItemAsync(
                ReferenceDataSets.DocumentTypes,
                "PASSPORT",
                new UpdateReferenceDataItemRequest("Passport (new)", DisplayOrder: 5)));

        Assert.True(renamed.IsSuccess, renamed.Error?.Message);

        Assert.Equal(0, await harness.SeedReferenceDataAsync());

        var items = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .ListItemsAsync(ReferenceDataSets.DocumentTypes, includeInactive: true));

        var passport = items.Value.Single(item => item.Code == "PASSPORT");

        Assert.Equal("Passport (new)", passport.LabelEn);
        Assert.Equal(5, passport.DisplayOrder);
    }

    [Fact]
    public async Task A_row_nothing_holds_can_be_deleted_and_a_held_row_cannot()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await harness.SeedReferenceDataAsync();

        await harness.WriteAsync(async services =>
        {
            var db = services.GetRequiredService<OptimaFY.OptimumCore.Persistence.OptimumCoreDbContext>();

            await services.GetRequiredService<ReferenceDataUsageLog>().RecordAsync(
                ReferenceDataSets.Genders,
                "MALE",
                ReferenceDataUsedBy.Client,
                Guid.NewGuid(),
                "ACME",
                actor: "test");

            await db.SaveChangesAsync();
        });

        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .DeleteAsync(ReferenceDataSets.Genders, "MALE"));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.LookupInUse, refused.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(refused.Error.Code));

        var usage = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .ListUsageAsync(ReferenceDataSets.Genders, "MALE"));

        Assert.True(usage.IsSuccess, usage.Error?.Message);
        Assert.Equal("ACME", Assert.Single(usage.Value).UsedByLabel);

        var deleted = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .DeleteAsync(ReferenceDataSets.Genders, "FEMALE"));

        Assert.True(deleted.IsSuccess, deleted.Error?.Message);
        Assert.True(deleted.Value.Deleted);

        var listed = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .ListItemsAsync(ReferenceDataSets.Genders, includeInactive: true));

        Assert.DoesNotContain(listed.Value, item => item.Code == "FEMALE");
    }

    [Fact]
    public async Task A_typed_master_refuses_deletion_and_points_at_deactivation()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await harness.SeedLookupsAsync();

        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .DeleteAsync(ReferenceDataSets.Countries, "SA"));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.LookupDeleteNotSupported, refused.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(refused.Error.Code));
    }

    [Fact]
    public async Task A_held_row_cannot_be_deactivated_either()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await harness.SeedReferenceDataAsync();

        await harness.WriteAsync(async services =>
        {
            var db = services.GetRequiredService<OptimaFY.OptimumCore.Persistence.OptimumCoreDbContext>();

            await services.GetRequiredService<ReferenceDataUsageLog>().RecordAsync(
                ReferenceDataSets.DocumentTypes,
                "PASSPORT",
                ReferenceDataUsedBy.ClientCheck,
                Guid.NewGuid(),
                "ACME / IDENTITY",
                actor: "test");

            await db.SaveChangesAsync();
        });

        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .SetActiveAsync(ReferenceDataSets.DocumentTypes, "PASSPORT", active: false));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.LookupInUse, refused.Error!.Code);

        var deactivated = await harness.WriteAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .SetActiveAsync(ReferenceDataSets.DocumentTypes, "OTHER", active: false));

        Assert.True(deactivated.IsSuccess, deactivated.Error?.Message);
        Assert.False(deactivated.Value.IsActive);
    }

    [Fact]
    public async Task A_typed_master_row_answers_in_the_same_shape_as_a_flat_row()
    {
        await using var harness = await OptimumCoreHarness.CreateAsync();
        await harness.SeedLookupsAsync();

        var countries = await harness.ReadAsync(services => services
            .GetRequiredService<ReferenceDataAdmin>()
            .ListItemsAsync(ReferenceDataSets.Countries, includeInactive: false));

        Assert.True(countries.IsSuccess, countries.Error?.Message);
        Assert.NotEmpty(countries.Value);
        Assert.All(countries.Value, item => Assert.Equal(ReferenceDataSets.Countries, item.SetCode));
        Assert.All(countries.Value, item => Assert.False(string.IsNullOrWhiteSpace(item.LabelEn)));
    }
}

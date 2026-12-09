using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Application.Clients;
using Xunit;

namespace OptimaFY.Tests.OptimumCore;

/// <summary>
/// Client-level check authoring: a client may write a check of its own, and that check is frozen exactly like an
/// adopted one - including its <c>optionsFrom</c> dropdowns, which are read from the reference data once and
/// written into the body. The two origins share a table but not a revision path.
/// </summary>
public sealed class ClientCheckAdminTests
{
    private const string IdentityBody = """
        { "code": "IDENTITY", "title": "Identity", "titleAr": "الهوية", "fields": [
          { "code": "documentType", "label": "Document type", "labelAr": "نوع المستند", "dataType": "dropdown", "required": true, "optionsFrom": "document-types" },
          { "code": "gender", "label": "Gender", "labelAr": "الجنس", "dataType": "dropdown", "required": false, "optionsFrom": "genders" } ] }
        """;

    private const string IdentityBodyV2 = """
        { "code": "IDENTITY", "title": "Identity", "titleAr": "الهوية", "fields": [
          { "code": "documentType", "label": "Document type", "labelAr": "نوع المستند", "dataType": "dropdown", "required": true, "optionsFrom": "document-types" },
          { "code": "gender", "label": "Gender", "labelAr": "الجنس", "dataType": "dropdown", "required": false, "optionsFrom": "genders" },
          { "code": "expiry", "label": "Expiry", "labelAr": "تاريخ الانتهاء", "dataType": "date", "required": false } ] }
        """;

    private static AuthorClientCheckRequest Request(string body, string family = "Education") =>
        new("IDENTITY", "Identity check", body, CheckNameAr: "فحص الهوية", Family: family);

    private static async Task<OptimumCoreHarness> ReadyAsync()
    {
        var harness = await OptimumCoreHarness.CreateAsync();

        await harness.SeedReferenceDataAsync();

        return harness;
    }

    [Fact]
    public async Task Authoring_freezes_the_options_from_the_reference_data()
    {
        await using var harness = await ReadyAsync();
        var client = await harness.CreateClientAsync("ACME");

        var authored = await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .AuthorAsync(client.Id, Request(IdentityBody)));

        Assert.True(authored.IsSuccess, authored.Error?.Message);
        var parsed = CheckDefinitionValidator.ParseStored(authored.Value.DefinitionJson);

        Assert.True(parsed.IsSuccess, parsed.Error?.Message);

        Assert.Equal("IDENTITY", authored.Value.CheckCode);
        Assert.Equal(1, authored.Value.Version);
        Assert.Equal("Authored", authored.Value.Origin);
        Assert.Equal("Education", authored.Value.Family);
        Assert.Equal(2, authored.Value.FieldCount);
        Assert.Equal(2, parsed.Value.Fields.Count);

        var stored = parsed;

        var documentType = stored.Value.Fields.Single(field => field.Code == "documentType");

        // The provenance survives, and the options are frozen: the picker no longer reads the master.
        Assert.Equal("document-types", documentType.OptionsFrom);
        Assert.False(documentType.NeedsOptionResolution);
        Assert.Equal(
            OptimaFY.OptimumCore.Application.Lookups.ReferenceDataSeed.DocumentTypes.Length,
            documentType.Options!.Count);
        Assert.Equal("PASSPORT", documentType.Options[0].Value);
        Assert.Equal("Passport", documentType.Options[0].LabelEn);
        Assert.Equal("جواز السفر", documentType.Options[0].LabelAr);

        var gender = stored.Value.Fields.Single(field => field.Code == "gender");

        Assert.Equal(["MALE", "FEMALE"], gender.Options!.Select(option => option.Value).ToArray());
    }

    [Fact]
    public async Task A_body_naming_a_set_the_platform_does_not_hold_is_refused()
    {
        await using var harness = await ReadyAsync();
        var client = await harness.CreateClientAsync("ACME");

        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .AuthorAsync(client.Id, Request(IdentityBody.Replace("document-types", "shoe-sizes"))));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.LookupSetUnknown, refused.Error!.Code);
        Assert.Equal(400, ErrorCodes.ToStatusCode(refused.Error.Code));
    }

    [Fact]
    public async Task A_second_active_check_with_the_same_code_is_a_conflict()
    {
        await using var harness = await ReadyAsync();
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .AuthorAsync(client.Id, Request(IdentityBody)));

        var duplicate = await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .AuthorAsync(client.Id, Request(IdentityBody)));

        Assert.True(duplicate.IsFailure);
        Assert.Equal(ErrorCodes.ClientCheckCodeExists, duplicate.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(duplicate.Error.Code));
    }

    [Fact]
    public async Task A_revision_is_a_new_version_and_the_previous_body_stays_on_record()
    {
        await using var harness = await ReadyAsync();
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .AuthorAsync(client.Id, Request(IdentityBody)));

        var revised = await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .ReviseAsync(client.Id, "IDENTITY", Request(IdentityBodyV2)));

        Assert.True(revised.IsSuccess, revised.Error?.Message);
        Assert.Equal(2, revised.Value.Version);
        Assert.Equal(3, revised.Value.FieldCount);

        var revisions = await harness.ReadAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .ListRevisionsAsync(client.Id, "IDENTITY"));

        Assert.True(revisions.IsSuccess, revisions.Error?.Message);
        Assert.Equal([2, 1], revisions.Value.Select(revision => revision.Version).ToArray());
        Assert.All(revisions.Value, revision => Assert.Equal("Authored", revision.Origin));
        Assert.Contains("expiry", revisions.Value[0].SnapshotJson);
        Assert.DoesNotContain("expiry", revisions.Value[1].SnapshotJson);
        Assert.NotEqual(revisions.Value[0].Fingerprint, revisions.Value[1].Fingerprint);
    }

    [Fact]
    public async Task A_catalogue_copy_has_no_revision_path_here()
    {
        await using var harness = await ReadyAsync();
        var client = await harness.CreateClientAsync("ACME");

        var created = await harness.WriteAsync(services => services
            .GetRequiredService<OptimaFY.OptimumCore.Application.Definitions.CheckDefinitionCatalog>()
            .CreateAsync(new OptimaFY.OptimumCore.Application.Definitions.CreateCheckDefinitionRequest(
                "SALARY", "Salary certificate", "Payroll check.", Family: "Employment")));

        await harness.WriteAsync(services => services
            .GetRequiredService<OptimaFY.OptimumCore.Application.Definitions.CheckDefinitionCatalog>()
            .PublishAsync(created.Value.Id, new OptimaFY.OptimumCore.Application.Definitions.PublishCheckVersionRequest("""
                { "code": "SALARY", "title": "Salary certificate", "titleAr": "شهادة الراتب", "fields": [
                  { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": true } ] }
                """)));

        var adopted = await harness.WriteAsync(services => services
            .GetRequiredService<ClientConfigurationAdmin>()
            .AdoptCheckAsync(client.Id, new AdoptCheckRequest(created.Value.Id)));

        Assert.True(adopted.IsSuccess, adopted.Error?.Message);

        var refused = await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .ReviseAsync(client.Id, "SALARY", new AuthorClientCheckRequest(
                "SALARY", "Salary certificate", """
                { "code": "SALARY", "title": "Salary certificate", "titleAr": "شهادة الراتب", "fields": [
                  { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": false } ] }
                """, Family: "Employment")));

        Assert.True(refused.IsFailure);
        Assert.Equal(ErrorCodes.ClientCheckNotAuthored, refused.Error!.Code);
        Assert.Equal(409, ErrorCodes.ToStatusCode(refused.Error.Code));
    }

    [Fact]
    public async Task A_retired_check_leaves_the_list_and_its_code_can_be_authored_again()
    {
        await using var harness = await ReadyAsync();
        var client = await harness.CreateClientAsync("ACME");

        await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .AuthorAsync(client.Id, Request(IdentityBody)));

        var retired = await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .RetireAsync(client.Id, "IDENTITY"));

        Assert.True(retired.IsSuccess, retired.Error?.Message);

        var active = await harness.ReadAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .ListAsync(client.Id, includeRetired: false));

        Assert.True(active.IsSuccess, active.Error?.Message);
        Assert.Empty(active.Value);

        var everything = await harness.ReadAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .ListAsync(client.Id, includeRetired: true));

        var row = Assert.Single(everything.Value);

        Assert.Equal("Retired", row.Status);
        Assert.NotNull(row.RetiredAt);

        var again = await harness.WriteAsync(services => services
            .GetRequiredService<ClientCheckAdmin>()
            .AuthorAsync(client.Id, Request(IdentityBody)));

        Assert.True(again.IsSuccess, again.Error?.Message);
        Assert.Equal(1, again.Value.Version);
    }
}

using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OptimaFY.CaseEngine.Application;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.CaseEngine.Clients;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.Core.Workflows;
using Xunit;

namespace OptimaFY.Tests.Cases;

/// <summary>
/// The intake pipeline: resolve → validate (base64 documents plus field values) → create → pin → dispatch.
/// The rule under test is that a refusal never leaves a case behind - the case row is the last thing to
/// happen, not the first.
/// </summary>
public sealed class CaseIntakeTests
{
    private static readonly DateTimeOffset Now = new(2026, 4, 8, 10, 0, 0, TimeSpan.Zero);

    private const string SalarySchema = """
        { "code": "SALARY", "title": "Salary certificate", "titleAr": "شهادة الراتب", "fields": [
          { "code": "employeeName", "label": "Employee name", "labelAr": "اسم الموظف", "dataType": "text", "required": true } ] }
        """;

    private const string DegreeSchema = """
        { "code": "DEGREE", "title": "Degree attestation", "titleAr": "تصديق الشهادة", "fields": [
          { "code": "university", "label": "University", "labelAr": "الجامعة", "dataType": "text", "required": true } ] }
        """;

    private sealed class StubAgents : IAgentDirectoryClient
    {
        public Task<string?> SelectAgentAsync(string role, CancellationToken cancellationToken) =>
            Task.FromResult<string?>("agent-7");
    }

    private sealed class StubConfigurations : IClientConfigurationSource
    {
        public Task<ClientConfigurationLookup> LookupAsync(
            string clientCode,
            CancellationToken cancellationToken) =>
            Task.FromResult(ClientConfigurationLookup.Found(new ClientConfiguration(
                clientCode,
                IsActive: true,
                IsReady: true,
                Missing: [],
                Caseflow: new AdoptedCaseflow("optimafy-case-lifecycle", 3, "fp-workflow-3"),
                Checks: [new AdoptedCheck("SALARY", 2, "fp-salary-2", "Employment")])));
    }

    private sealed class StubResolver : IIntakeResolver
    {
        private readonly IntakeResolveResult _result;

        public StubResolver(IntakeResolveResult result) => _result = result;

        public Task<IntakeResolveResult> ResolveAsync(
            IntakeResolveRequest request,
            CancellationToken cancellationToken) => Task.FromResult(_result);
    }

    private static IntakeResolveResult Resolved(params string[] checkCodes) =>
        IntakeResolveResult.Resolved(new IntakeResolution(
            "ACM001",
            "PACK_STD",
            1,
            "fp-package-1",
            500m,
            "SAR",
            checkCodes.Select(code => new ResolvedIntakeCheck(
                code,
                code == "SALARY" ? "Salary certificate" : "Degree attestation",
                null,
                code == "SALARY" ? "Employment" : "Education",
                2,
                $"fp-{code.ToLowerInvariant()}-2",
                code != "SALARY",
                code != "SALARY" ? 150m : null,
                InPackage: true,
                code == "SALARY" ? SalarySchema : DegreeSchema)).ToArray(),
            500m + (checkCodes.Contains("DEGREE") ? 150m : 0m),
            []));

    private static (CaseService Service, CaseDbContext Db) Create(IIntakeResolver? resolver = null)
    {
        var options = new DbContextOptionsBuilder<CaseDbContext>()
            .UseInMemoryDatabase($"case-intake-{Guid.NewGuid():N}")
            .Options;

        var db = new CaseDbContext(options);

        var service = new CaseService(
            db,
            new FixedSystemClock(Now),
            SystemCurrentUser.Instance,
            new NoOpWorkflowOrchestrator(),
            new StubAgents(),
            new StubConfigurations(),
            Options.Create(new AssignmentOptions { AutoAssign = true }),
            NullLogger<CaseService>.Instance,
            resolver ?? new StubResolver(Resolved("SALARY", "DEGREE")));

        return (service, db);
    }

    private static IntakeDocument Document(
        string checkCode,
        string contentType = "application/pdf",
        string? valuesJson = null) => new(
        checkCode,
        $"{checkCode.ToLowerInvariant()}.pdf",
        contentType,
        Convert.ToBase64String(Encoding.UTF8.GetBytes($"evidence for {checkCode}")),
        valuesJson is null
            ? null
            : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(valuesJson));

    private static IntakeCaseRequest Request(params IntakeDocument[] documents) => new(
        "applicant-42",
        "Katherine Johnson",
        "katherine@example.com",
        "ACM001",
        SubjectName: "Katherine Johnson",
        ApplicantPhone: "+966500000000",
        SelectedOptionalChecks: ["DEGREE"],
        Documents: documents);

    [Fact]
    public async Task Intake_validates_pins_dispatches_and_acknowledges()
    {
        var (service, db) = Create();

        var result = await service.IntakeAsync(Request(
            Document("SALARY", valuesJson: """{ "employeeName": "Katherine" }"""),
            Document("DEGREE", valuesJson: """{ "university": "King Saud" }""")));

        Assert.True(result.IsSuccess, result.Error?.Message);

        var response = result.Value;

        Assert.Equal(CaseStage.InProgress, response.Stage);
        Assert.Equal("agent-7", response.OwnerAgentId);
        Assert.Equal("PACK_STD", response.PackageCode);
        Assert.Equal(500m, response.PackagePrice);
        Assert.Equal(650m, response.QuoteTotal);
        Assert.Equal("SAR", response.PackageCurrency);
        Assert.Equal(["DEGREE", "SALARY"], response.Checks.Select(check => check.CheckCode).OrderBy(code => code).ToArray());
        Assert.Equal("Education", response.Checks.Single(check => check.CheckCode == "DEGREE").Family);

        // The case row carries the pinned snapshot, and the evidence and values are stored beside it.
        var stored = await db.Cases.Include(file => file.Checks).SingleAsync();
        Assert.True(stored.IsConfigurationPinned);
        Assert.Equal("PACK_STD", stored.Configuration!.Package!.PackageCode);
        Assert.Equal(650m, stored.Configuration.QuoteTotal);

        Assert.Equal(2, db.CaseDocuments.Count());
        Assert.Equal(2, db.CaseCheckSubmissions.Count());

        var submission = await db.CaseCheckSubmissions.SingleAsync(row => row.CheckCode == "SALARY");
        Assert.Equal(2, submission.CheckVersion);
        Assert.Contains("Katherine", submission.ValuesJson);

        // submitted + assigned + activated + checks-started + the acknowledgement request.
        Assert.Contains(db.OutboxMessages, message => message.EventType == EventTypes.NotificationRequested);
        Assert.Contains(db.OutboxMessages, message => message.EventType == EventTypes.CaseChecksStarted);
    }

    [Fact]
    public async Task A_check_without_a_document_refuses_the_intake_before_the_case_exists()
    {
        var (service, db) = Create();

        var result = await service.IntakeAsync(Request(
            Document("SALARY", valuesJson: """{ "employeeName": "Katherine" }""")));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.IntakeDocumentMissing, result.Error!.Code);
        Assert.Empty(db.Cases);
    }

    [Fact]
    public async Task A_disallowed_document_type_or_field_failure_is_reported_per_check()
    {
        var (service, db) = Create();

        var wrongType = await service.IntakeAsync(Request(
            Document("SALARY", contentType: "application/zip", valuesJson: """{ "employeeName": "Katherine" }"""),
            Document("DEGREE", valuesJson: """{ "university": "King Saud" }""")));

        Assert.Equal(ErrorCodes.DocumentTypeNotAllowed, wrongType.Error!.Code);

        var missingField = await service.IntakeAsync(Request(
            Document("SALARY", valuesJson: """{ "employeeName": "" }"""),
            Document("DEGREE", valuesJson: """{ "university": "King Saud" }""")));

        Assert.True(missingField.IsFailure);
        Assert.Equal(ErrorCodes.ValidationFailed, missingField.Error!.Code);
        Assert.Contains("SALARY.employeeName", missingField.Error.ValidationErrors!.Keys);

        Assert.Empty(db.Cases);
    }

    [Fact]
    public async Task An_unresolvable_or_refused_intake_never_creates_a_case()
    {
        var (unavailableService, unavailableDb) = Create(
            new StubResolver(IntakeResolveResult.Unavailable("OptimumCore is down.")));

        var unavailable = await unavailableService.IntakeAsync(Request(Document("SALARY")));

        Assert.Equal(ErrorCodes.DependencyUnavailable, unavailable.Error!.Code);
        Assert.Equal(503, ErrorCodes.ToStatusCode(unavailable.Error.Code));
        Assert.Empty(unavailableDb.Cases);

        var (refusedService, refusedDb) = Create(
            new StubResolver(IntakeResolveResult.Rejected(
                ErrorCodes.ClientNotReady, "Client 'ACM001' is not ready for cases.")));

        var refused = await refusedService.IntakeAsync(Request(Document("SALARY")));

        Assert.Equal(ErrorCodes.ClientNotReady, refused.Error!.Code);
        Assert.Empty(refusedDb.Cases);
    }
}

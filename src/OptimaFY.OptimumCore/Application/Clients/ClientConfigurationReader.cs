using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Validation;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>The client's active workflow binding, as the configuration screen reads it.</summary>
public sealed record ClientCaseflowResponse(
    Guid Id,
    string DefinitionId,
    int Version,
    int LatestVersion,
    bool UpdateAvailable,
    string Description,
    string Status,
    DateTimeOffset EffectiveFrom,
    string CreatedBy,
    string WorkflowJson);

/// <summary>The client's active copy of one check definition.</summary>
public sealed record ClientCheckResponse(
    Guid Id,
    string CheckCode,
    string CheckNameEn,
    string? CheckNameAr,
    string Family,
    int Version,
    int LatestVersion,
    bool UpdateAvailable,
    string Status,
    string DefinitionJson,
    DateTimeOffset CreatedAt);

/// <summary>The client's active package: the frozen copy of the package version it subscribed to.</summary>
public sealed record ClientPackageResponse(
    Guid Id,
    string PackageCode,
    string PackageNameEn,
    string? PackageNameAr,
    int Version,
    int LatestVersion,
    bool UpdateAvailable,
    decimal Price,
    string Currency,
    string Status,
    IReadOnlyList<CheckPackageMemberResponse> Checks,
    string DefinitionJson,
    DateTimeOffset CreatedAt);

/// <summary>One line of a package quote: a member check, its family and what it contributes.</summary>
public sealed record PackageQuoteLine(
    string CheckCode,
    string Family,
    bool IsOptional,
    decimal? UnitCost,
    bool Selected);

/// <summary>
/// Package price plus the selected optional members (D4). <see cref="Total"/> is what the applicant is
/// quoted; a required member never adds to it, because its cost is already inside the package price.
/// </summary>
public sealed record PackageQuoteResponse(
    string PackageCode,
    int Version,
    decimal PackagePrice,
    string Currency,
    IReadOnlyList<PackageQuoteLine> Lines,
    decimal Total);

/// <summary>One line of the change timeline. The JSON snapshot stays out of the list on purpose.</summary>
public sealed record ConfigurationHistoryResponse(
    Guid Id,
    string ConfigurationType,
    string ReferenceCode,
    int FromVersion,
    int ToVersion,
    string ChangeType,
    DateTimeOffset ChangedAt,
    string ChangedBy);

/// <summary>Everything a client is configured with, in one response.</summary>
public sealed record ClientConfigurationResponse(
    ClientResponse Client,
    ClientCaseflowResponse? Caseflow,
    ClientPackageResponse? Package,
    IReadOnlyList<ClientCheckResponse> Checks,
    IReadOnlyList<ConfigurationHistoryResponse> History);

/// <summary>The outcome of validating submitted check data.</summary>
public sealed record CheckValidationResponse(
    string CheckCode,
    int Version,
    IReadOnlyDictionary<string, string> Values);

/// <summary>
/// What CaseEngine fetches when it materialises a client's workflow. It carries the client code (the
/// value that appears on a case), the source version and the fingerprint of the exact bytes served.
/// </summary>
public sealed record InternalCaseflowResponse(
    string ClientCode,
    string DefinitionId,
    int Version,
    string Fingerprint,
    string WorkflowJson);

/// <summary>
/// What CaseEngine pins a case to. It is the same question as <see cref="ClientCaseflowResponse"/> plus
/// the adopted checks, answered for the client code a case carries, with fingerprints instead of bodies:
/// a case must be able to prove which bytes it started under, not to carry them.
/// </summary>
public sealed record InternalClientConfigurationResponse(
    string ClientCode,
    bool IsActive,
    bool IsReady,
    IReadOnlyList<string> Missing,
    InternalCaseflowSnapshot? Caseflow,
    InternalPackageSnapshot? Package,
    IReadOnlyList<InternalCheckSnapshot> Checks);

public sealed record InternalCaseflowSnapshot(string DefinitionId, int Version, string Fingerprint);

/// <summary>
/// One check a case may run, with the family it reports under and - when it came in through a package -
/// whether it was optional and what it costs. <c>DefinitionJson</c> is only filled by the intake resolve,
/// which is where CaseEngine gets the schema it validates an applicant's documents against (D2).
/// </summary>
public sealed record InternalCheckSnapshot(
    string CheckCode,
    int Version,
    string Fingerprint,
    string? Family = null,
    bool IsOptional = false,
    decimal? UnitCost = null,
    string? DefinitionJson = null);

/// <summary>The package a case runs under (D6): the sold unit, its version and its price.</summary>
public sealed record InternalPackageSnapshot(
    string PackageCode,
    int Version,
    string Fingerprint,
    decimal Price,
    string Currency,
    IReadOnlyList<string> CheckCodes);

/// <summary>
/// The read side of client configuration - one call for the whole configuration screen, so the UI does
/// not have to stitch three endpoints together and race itself.
/// <para>
/// <c>updateAvailable</c> is computed on every read by comparing the copy's source version with the
/// catalogue's current version. It is never stored, so a publish that happened one second ago is
/// visible one second later.
/// </para>
/// </summary>
public sealed class ClientConfigurationReader
{
    private readonly OptimumCoreDbContext _db;
    private readonly ClientDirectory _clients;

    public ClientConfigurationReader(OptimumCoreDbContext db, ClientDirectory clients)
    {
        _db = db;
        _clients = clients;
    }

    public async Task<Result<ClientConfigurationResponse>> GetAsync(
        Guid clientId,
        bool includeHistory,
        CancellationToken cancellationToken = default)
    {
        var client = await _clients.GetAsync(clientId, cancellationToken);

        if (client.IsFailure)
        {
            return Result<ClientConfigurationResponse>.Fail(client.Error!);
        }

        var caseflows = await _db.ClientCaseflows.AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .OrderByDescending(row => row.EffectiveFrom)
            .ToArrayAsync(cancellationToken);

        var checks = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.CheckCode)
            .ToArrayAsync(cancellationToken);

        var packages = await _db.ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == clientId && row.Status == ConfigurationStatus.Active)
            .ToArrayAsync(cancellationToken);

        var caseflow = caseflows.Length == 0
            ? null
            : await ProjectCaseflowAsync(caseflows[0], cancellationToken);

        var package = packages.Length == 0
            ? null
            : await ProjectPackageAsync(packages[0], cancellationToken);

        var checkRows = new List<ClientCheckResponse>(checks.Length);

        foreach (var check in checks)
        {
            checkRows.Add(await ProjectCheckAsync(check, cancellationToken));
        }

        var history = includeHistory
            ? await HistoryAsync(clientId, cancellationToken)
            : [];

        return Result<ClientConfigurationResponse>.Ok(new ClientConfigurationResponse(
            client.Value, caseflow, package, checkRows, history));
    }

    public async Task<IReadOnlyList<ConfigurationHistoryResponse>> HistoryAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        return await _db.ConfigurationHistory.AsNoTracking()
            .Where(entry => entry.ClientId == clientId)
            .OrderByDescending(entry => entry.ChangedAt)
            .Select(entry => new ConfigurationHistoryResponse(
                entry.Id,
                entry.ConfigurationType,
                entry.ReferenceCode,
                entry.FromVersion,
                entry.ToVersion,
                entry.ChangeType.ToString(),
                entry.ChangedAt,
                entry.ChangedBy))
            .ToArrayAsync(cancellationToken);
    }

    /// <summary>
    /// Validates submitted data against the client's own frozen copy. A check the client has not
    /// adopted answers <c>check_not_configured_for_client</c> rather than falling back to the global
    /// catalogue: adopting is what grants the right to submit.
    /// </summary>
    public async Task<Result<CheckValidationResponse>> ValidateCheckAsync(
        Guid clientId,
        string checkCode,
        IReadOnlyDictionary<string, JsonElement>? values,
        CancellationToken cancellationToken = default)
    {
        var client = await _clients.GetAsync(clientId, cancellationToken);

        if (client.IsFailure)
        {
            return Result<CheckValidationResponse>.Fail(client.Error!);
        }

        var folded = CoreCheckDefinition.Normalize(checkCode);

        var copy = await _db.ClientCheckDefinitions.AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientId == clientId
                && row.CheckCode == folded
                && row.Status == ConfigurationStatus.Active, cancellationToken);

        if (copy is null)
        {
            return Result<CheckValidationResponse>.Fail(ErrorCodes.CheckNotConfigured,
                $"Client '{client.Value.ClientCode}' has not adopted check '{folded}'.");
        }

        var schema = CheckDefinitionValidator.ParseStored(copy.DefinitionJson);

        if (schema.IsFailure)
        {
            // The copy was validated at publish time, so this is a data-integrity alarm.
            return Result<CheckValidationResponse>.Fail(ErrorCodes.CheckDefinitionInvalid,
                $"The stored definition for check '{folded}' is unreadable.");
        }

        var validated = CheckDataValidator.Validate(schema.Value, values);

        return validated.IsFailure
            ? Result<CheckValidationResponse>.Fail(validated.Error!)
            : Result<CheckValidationResponse>.Ok(new CheckValidationResponse(
                copy.CheckCode, copy.SourceVersion, validated.Value));
    }

    /// <summary>
    /// The active case flow for a client, by id. This is the 5a consumption surface: OptimumCore serves
    /// the frozen copy and the fingerprint of the exact bytes, so the consumer can prove what it loaded.
    /// </summary>
    public async Task<Result<InternalCaseflowResponse>> GetCaseflowForClientAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        return client is null
            ? Result<InternalCaseflowResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.")
            : await CaseflowForAsync(client, cancellationToken);
    }

    /// <summary>The same answer keyed by the client code a case carries in <c>CaseFile.CustomerId</c>.</summary>
    public async Task<Result<InternalCaseflowResponse>> GetCaseflowForClientCodeAsync(
        string clientCode,
        CancellationToken cancellationToken = default)
    {
        var folded = Client.Normalize(clientCode);

        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.ClientCodeNormalized == folded, cancellationToken);

        return client is null
            ? Result<InternalCaseflowResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client '{folded}' does not exist.")
            : await CaseflowForAsync(client, cancellationToken);
    }

    /// <summary>
    /// Everything CaseEngine needs to pin a new case: the client's state, the workflow version it runs,
    /// the checks it has adopted, and - for each - the fingerprint of the exact bytes being served. The
    /// engine stores that snapshot, so "what did this case run under?" is answered later without asking
    /// this service what it thinks today.
    /// </summary>
    public async Task<Result<InternalClientConfigurationResponse>> GetConfigurationForClientCodeAsync(
        string clientCode,
        CancellationToken cancellationToken = default)
    {
        var folded = Client.Normalize(clientCode);

        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.ClientCodeNormalized == folded, cancellationToken);

        if (client is null)
        {
            return Result<InternalClientConfigurationResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client '{folded}' does not exist.");
        }

        var caseflow = await _db.ClientCaseflows.AsNoTracking()
            .Where(row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active)
            .OrderByDescending(row => row.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);

        var checks = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.CheckCode)
            .ToArrayAsync(cancellationToken);

        var packageCopy = await _db.ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active)
            .OrderByDescending(row => row.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var packageSchema = packageCopy is null
            ? null
            : CheckPackageSchema.Parse(packageCopy.DefinitionJson);

        var missing = ClientReadiness.Missing(client, caseflow, checks);

        return Result<InternalClientConfigurationResponse>.Ok(new InternalClientConfigurationResponse(
            client.ClientCode,
            client.IsActive,
            missing.Length == 0,
            missing,
            caseflow is null
                ? null
                : new InternalCaseflowSnapshot(
                    caseflow.SourceDefinitionId,
                    caseflow.SourceVersion,
                    WorkflowDefinitionRules.Fingerprint(caseflow.WorkflowJson)),
            packageCopy is null || packageSchema is null
                ? null
                : new InternalPackageSnapshot(
                    packageCopy.PackageCode,
                    packageCopy.SourceVersion,
                    WorkflowDefinitionRules.Fingerprint(packageCopy.DefinitionJson),
                    packageCopy.Price,
                    packageCopy.Currency,
                    packageSchema.AllCheckCodes),
            checks
                .Select(check => new InternalCheckSnapshot(
                    check.CheckCode,
                    check.SourceVersion,
                    WorkflowDefinitionRules.Fingerprint(check.DefinitionJson),
                    FamilyOf(check),
                    MemberOf(packageSchema, check.CheckCode)?.IsOptional ?? false,
                    MemberOf(packageSchema, check.CheckCode)?.UnitCost))
                .ToArray()));
    }

    /// <summary>The package terms of a check, or null when the check is an extra outside the package.</summary>
    private static CheckPackageMemberSchema? MemberOf(CheckPackageSchema? schema, string checkCode) =>
        schema?.Checks.FirstOrDefault(member =>
            string.Equals(member.CheckCode, checkCode, StringComparison.OrdinalIgnoreCase));

    private async Task<ClientPackageResponse> ProjectPackageAsync(
        ClientCheckPackage row,
        CancellationToken cancellationToken)
    {
        var latest = await _db.CheckPackages.AsNoTracking()
            .Where(package => package.Id == row.SourcePackageDefinitionId)
            .Select(package => package.CurrentVersion)
            .FirstOrDefaultAsync(cancellationToken);

        var schema = CheckPackageSchema.Parse(row.DefinitionJson);

        return new ClientPackageResponse(
            row.Id,
            row.PackageCode,
            row.PackageNameEn,
            row.PackageNameAr,
            row.SourceVersion,
            latest,
            UpdateAvailable: latest > row.SourceVersion,
            row.Price,
            row.Currency,
            row.Status.ToString(),
            schema is null
                ? []
                : schema.Checks
                    .Select(member => new CheckPackageMemberResponse(
                        member.CheckCode, member.IsOptional, member.UnitCost))
                    .ToArray(),
            row.DefinitionJson,
            row.CreatedAt);
    }

    private async Task<Result<InternalCaseflowResponse>> CaseflowForAsync(
        Client client,
        CancellationToken cancellationToken)
    {
        var row = await _db.ClientCaseflows.AsNoTracking()
            .Where(caseflow => caseflow.ClientId == client.Id
                && caseflow.Status == ConfigurationStatus.Active)
            .OrderByDescending(caseflow => caseflow.EffectiveFrom)
            .FirstOrDefaultAsync(cancellationToken);

        return row is null
            ? Result<InternalCaseflowResponse>.Fail(ErrorCodes.CaseflowNotFound,
                $"Client '{client.ClientCode}' has no active workflow.")
            : Result<InternalCaseflowResponse>.Ok(new InternalCaseflowResponse(
                client.ClientCode,
                row.SourceDefinitionId,
                row.SourceVersion,
                WorkflowDefinitionRules.Fingerprint(row.WorkflowJson),
                row.WorkflowJson));
    }

    /// <summary>A copy pinned before families existed reports under its code prefix, never under nothing.</summary>
    private static string FamilyOf(ClientCheckDefinition row) =>
        string.IsNullOrWhiteSpace(row.Family) ? CheckFamily.FromCheckCode(row.CheckCode) : row.Family;

    private async Task<ClientCaseflowResponse> ProjectCaseflowAsync(
        ClientCaseflow row,
        CancellationToken cancellationToken)
    {
        var latest = await _db.WorkflowDefinitions.AsNoTracking()
            .Where(definition => definition.DefinitionId == row.SourceDefinitionId)
            .Select(definition => definition.CurrentVersion)
            .FirstOrDefaultAsync(cancellationToken);

        return new ClientCaseflowResponse(
            row.Id,
            row.SourceDefinitionId,
            row.SourceVersion,
            latest,
            UpdateAvailable: latest > row.SourceVersion,
            row.Description,
            row.Status.ToString(),
            row.EffectiveFrom,
            row.CreatedBy,
            row.WorkflowJson);
    }

    private async Task<ClientCheckResponse> ProjectCheckAsync(
        ClientCheckDefinition row,
        CancellationToken cancellationToken)
    {
        var latest = await _db.CheckDefinitions.AsNoTracking()
            .Where(definition => definition.Id == row.SourceCheckDefinitionId)
            .Select(definition => definition.CurrentVersion)
            .FirstOrDefaultAsync(cancellationToken);

        return new ClientCheckResponse(
            row.Id,
            row.CheckCode,
            row.CheckNameEn,
            row.CheckNameAr,
            FamilyOf(row),
            row.SourceVersion,
            latest,
            UpdateAvailable: latest > row.SourceVersion,
            row.Status.ToString(),
            row.DefinitionJson,
            row.CreatedAt);
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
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
    int Version,
    int LatestVersion,
    bool UpdateAvailable,
    string Status,
    string DefinitionJson,
    DateTimeOffset CreatedAt);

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

        var caseflow = caseflows.Length == 0
            ? null
            : await ProjectCaseflowAsync(caseflows[0], cancellationToken);

        var checkRows = new List<ClientCheckResponse>(checks.Length);

        foreach (var check in checks)
        {
            checkRows.Add(await ProjectCheckAsync(check, cancellationToken));
        }

        var history = includeHistory
            ? await HistoryAsync(clientId, cancellationToken)
            : [];

        return Result<ClientConfigurationResponse>.Ok(new ClientConfigurationResponse(
            client.Value, caseflow, checkRows, history));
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
            row.SourceVersion,
            latest,
            UpdateAvailable: latest > row.SourceVersion,
            row.Status.ToString(),
            row.DefinitionJson,
            row.CreatedAt);
    }
}

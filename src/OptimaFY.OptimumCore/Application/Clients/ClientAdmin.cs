using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

public sealed record CreateClientRequest(
    string? ClientCode,
    string? ClientNameEn,
    string? ClientAddressEn,
    Guid? KamAgentId = null,
    string? ClientNameAr = null,
    string? ClientAddressAr = null);

public sealed record UpdateClientRequest(
    string? ClientNameEn = null,
    string? ClientAddressEn = null,
    string? ClientNameAr = null,
    string? ClientAddressAr = null);

public sealed record AssignKamRequest(Guid? KamAgentId);

/// <summary>
/// The client master's write path. Three rules are enforced here and nowhere else:
/// <list type="number">
///   <item>the client code is unique and conformed (case-insensitively, on every provider);</item>
///   <item>a KAM must be an active agent holding the <c>key_account_manager</c> role;</item>
///   <item>a deactivated client cannot be deactivated again, and reactivating never re-arms a
///     retired workflow - the operator re-adopts one explicitly.</item>
/// </list>
/// </summary>
public sealed class ClientAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly KamDirectory _kams;
    private readonly ClientDirectory _directory;

    public ClientAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        UserAuditLog audit,
        KamDirectory kams,
        ClientDirectory directory)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _kams = kams;
        _directory = directory;
    }

    public async Task<Result<ClientResponse>> CreateAsync(
        CreateClientRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = Client.Normalize(request.ClientCode);

        if (!Client.IsValidCode(code))
        {
            return Result<ClientResponse>.Fail(AppError.Validation(nameof(request.ClientCode),
                $"A client code is {Client.MinCodeLength}-{Client.MaxCodeLength} letters, digits or dashes."));
        }

        if (string.IsNullOrWhiteSpace(request.ClientNameEn))
        {
            return Result<ClientResponse>.Fail(AppError.Validation(
                nameof(request.ClientNameEn), "A client name is required."));
        }

        if (string.IsNullOrWhiteSpace(request.ClientAddressEn))
        {
            return Result<ClientResponse>.Fail(AppError.Validation(
                nameof(request.ClientAddressEn), "A client address is required."));
        }

        if (await _db.Clients.AnyAsync(client => client.ClientCodeNormalized == code, cancellationToken))
        {
            return Result<ClientResponse>.Fail(ErrorCodes.ClientCodeExists,
                $"A client with code '{code}' already exists.");
        }

        if (await _kams.CheckEligibleAsync(request.KamAgentId, cancellationToken) is { } kamError)
        {
            return Result<ClientResponse>.Fail(kamError);
        }

        var client = Client.Register(
            code,
            request.ClientNameEn,
            request.ClientAddressEn,
            request.KamAgentId,
            _clock.UtcNow,
            request.ClientNameAr,
            request.ClientAddressAr);

        _db.Clients.Add(client);

        _audit.Record(UserAuditActions.ClientRegistered, AuditEntityTypes.Client, client.Id,
            $"{client.ClientCode} registered" +
            (request.KamAgentId is { } kam ? $" under key account manager {kam}." : "."));

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    public async Task<Result<ClientResponse>> UpdateAsync(
        Guid clientId,
        UpdateClientRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return ClientDirectory.NotFound(clientId);
        }

        var before = client.ClientNameEn;

        client.Update(request.ClientNameEn, request.ClientAddressEn, _clock.UtcNow,
            request.ClientNameAr, request.ClientAddressAr);

        if (client.ClientNameEn != before)
        {
            _audit.Record(UserAuditActions.ClientUpdated, AuditEntityTypes.Client, client.Id,
                $"{client.ClientCode} renamed from '{before}' to '{client.ClientNameEn}'.");
        }
        else
        {
            _audit.Record(UserAuditActions.ClientUpdated, AuditEntityTypes.Client, client.Id,
                $"{client.ClientCode} details updated.");
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>
    /// Hands a client to another account manager. Clearing the owner is allowed here but reported, so a
    /// client can be parked between owners without inventing a placeholder agent.
    /// </summary>
    public async Task<Result<ClientResponse>> AssignKamAsync(
        Guid clientId,
        Guid? kamAgentId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return ClientDirectory.NotFound(clientId);
        }

        if (await _kams.CheckEligibleAsync(kamAgentId, cancellationToken) is { } kamError)
        {
            return Result<ClientResponse>.Fail(kamError);
        }

        var previous = client.KamAgentId;

        client.AssignKam(kamAgentId, _clock.UtcNow);

        _audit.Record(UserAuditActions.ClientKamChanged, AuditEntityTypes.Client, client.Id,
            kamAgentId is null
                ? $"{client.ClientCode} has no key account manager."
                : $"{client.ClientCode} moved from key account manager {previous?.ToString() ?? "none"} " +
                  $"to {kamAgentId}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>
    /// Deactivates a client. An active case flow is retired with it, because a client that may not
    /// receive cases must not keep a live binding that implies it can.
    /// </summary>
    public async Task<Result<ClientResponse>> SetActiveAsync(
        Guid clientId,
        bool active,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return ClientDirectory.NotFound(clientId);
        }

        if (client.IsActive == active)
        {
            return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
        }

        var now = _clock.UtcNow;

        if (active)
        {
            client.Activate(now);

            _audit.Record(UserAuditActions.ClientActivated, AuditEntityTypes.Client, client.Id,
                $"{client.ClientCode} reactivated.");
        }
        else
        {
            client.Deactivate(now);

            _audit.Record(UserAuditActions.ClientDeactivated, AuditEntityTypes.Client, client.Id,
                $"{client.ClientCode} deactivated.");
        }

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }
}

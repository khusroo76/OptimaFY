using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Lookups;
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
/// Puts a client in a country, or takes it out of one. Only the code is submitted: the label the screen prints is
/// frozen from the master at that moment, so the caller cannot invent a country the master does not hold.
/// </summary>
public sealed record SetClientCountryRequest(string? CountryCode);

/// <summary>
/// The client master's write path. Four rules are enforced here and nowhere else:
/// <list type="number">
///   <item>the client code is unique and conformed (case-insensitively, on every provider);</item>
///   <item>a KAM must be an active agent holding the <c>key_account_manager</c> role;</item>
///   <item>moving a client between account managers is a migration: it is recorded on the client's
///     timeline, and the client may only be left without a KAM when it has no case in flight - an
///     orphaned client with live cases is exactly what this rule exists to prevent;</item>
///   <item>deactivating a client deactivates its in-flight cases, and a deactivated client cannot be
///     deactivated again. Reactivating never re-arms a retired workflow - the operator re-adopts one.</item>
/// </list>
/// </summary>
public sealed partial class ClientAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly KamDirectory _kams;
    private readonly ClientDirectory _directory;
    private readonly IInFlightCaseGateway _cases;
    private readonly ICurrentUser _currentUser;
    private readonly ReferenceDataUsageLog _usage;

    public ClientAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        UserAuditLog audit,
        KamDirectory kams,
        ClientDirectory directory,
        IInFlightCaseGateway cases,
        ICurrentUser currentUser,
        ReferenceDataUsageLog usage)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _kams = kams;
        _directory = directory;
        _cases = cases;
        _currentUser = currentUser;
        _usage = usage;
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

        var summary = client.ClientNameEn != before
            ? $"{client.ClientCode} renamed from '{before}' to '{client.ClientNameEn}'."
            : $"{client.ClientCode} details updated.";

        _audit.Record(UserAuditActions.ClientUpdated, AuditEntityTypes.Client, client.Id, summary);

        RecordTimeline(client, summary);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>
    /// Puts the client in a country, and freezes what the master said at that moment. The master is data an
    /// administrator edits; the client's country is a fact about the client, so the snapshot is taken here, once,
    /// and the usage register is told - which is what stops the country row being deleted while a client sits in it.
    /// </summary>
    public async Task<Result<ClientResponse>> SetCountryAsync(
        Guid clientId,
        string? countryCode,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return ClientDirectory.NotFound(clientId);
        }

        var previousCode = client.CountryCode;
        var code = string.IsNullOrWhiteSpace(countryCode) ? null : Country.Normalize(countryCode);
        CountrySnapshot? snapshot = null;

        if (code is not null)
        {
            var country = await _db.Countries.AsNoTracking()
                .FirstOrDefaultAsync(entity => entity.Code == code, cancellationToken);

            if (country is null)
            {
                return Result<ClientResponse>.Fail(ErrorCodes.CountryNotFound,
                    $"No country exists with the code '{code}'.");
            }

            if (!country.IsActive)
            {
                return Result<ClientResponse>.Fail(ErrorCodes.CountryInactive,
                    $"Country '{code}' is deactivated; reactivate it before placing a client in it.");
            }

            snapshot = CountrySnapshot.From(country, _clock.UtcNow);
        }

        client.SetCountry(code, _clock.UtcNow, snapshot?.ToJson());

        if (code is null)
        {
            await _usage.ReleaseAsync(
                ReferenceDataSets.Countries, previousCode ?? string.Empty,
                ReferenceDataUsedBy.Client, client.Id, cancellationToken);
        }

        if (snapshot is not null)
        {
            if (previousCode is not null &&
                !string.Equals(previousCode, code, StringComparison.OrdinalIgnoreCase))
            {
                await _usage.ReleaseAsync(
                    ReferenceDataSets.Countries, previousCode, ReferenceDataUsedBy.Client, client.Id,
                    cancellationToken);
            }

            await _usage.RecordAsync(
                ReferenceDataSets.Countries,
                code!,
                ReferenceDataUsedBy.Client,
                client.Id,
                client.ClientCode,
                new LookupSnapshot(
                    ReferenceDataSets.Countries,
                    code!,
                    snapshot.LabelEn,
                    snapshot.LabelAr,
                    Description: null,
                    AttributesJson: snapshot.PhoneCode,
                    snapshot.CapturedAt),
                _currentUser.SubjectName,
                cancellationToken);
        }

        var summary = code is null
            ? $"{client.ClientCode} has no country."
            : $"{client.ClientCode} is in {(snapshot is null ? code : snapshot.LabelEn)} ({code}).";

        _audit.Record(UserAuditActions.ClientUpdated, AuditEntityTypes.Client, client.Id, summary);

        RecordTimeline(client, summary);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>
    /// Hands a client to another account manager. This is a migration, not a re-tag: the move is recorded
    /// on the client's configuration timeline, and clearing the owner is only allowed while the client has
    /// no case in flight - an orphaned client with live cases is exactly what this rule prevents.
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

        if (kamAgentId is null && await OrphanBlockerAsync(client.ClientCode, cancellationToken) is { } blocker)
        {
            return Result<ClientResponse>.Fail(blocker);
        }

        var previous = client.KamAgentId;

        client.AssignKam(kamAgentId, _clock.UtcNow);

        var summary = kamAgentId is null
            ? $"{client.ClientCode} has no key account manager."
            : $"{client.ClientCode} moved from key account manager {previous?.ToString() ?? "none"} " +
              $"to {kamAgentId}.";

        _audit.Record(UserAuditActions.ClientKamChanged, AuditEntityTypes.Client, client.Id, summary);

        RecordTimeline(client, summary);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>
    /// Activates or deactivates a client. Deactivation first cancels the client's in-flight cases in the
    /// case engine: a client that may not receive cases must not keep running them either, and if the
    /// engine cannot be told, the client is left active rather than left half-closed.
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

        if (active)
        {
            client.Activate(_clock.UtcNow);

            _audit.Record(UserAuditActions.ClientActivated, AuditEntityTypes.Client, client.Id,
                $"{client.ClientCode} reactivated.");

            RecordTimeline(client, $"{client.ClientCode} reactivated.");

            await _db.SaveChangesAsync(cancellationToken);

            return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
        }

        var cancelled = await _cases.DeactivateClientAsync(
            client.ClientCode,
            $"Client {client.ClientCode} was deactivated.",
            cancellationToken);

        if (cancelled.IsFailure)
        {
            return Result<ClientResponse>.Fail(cancelled.Error!);
        }

        client.Deactivate(_clock.UtcNow);

        var summary = cancelled.Value == 0
            ? $"{client.ClientCode} deactivated."
            : $"{client.ClientCode} deactivated; {cancelled.Value} in-flight case(s) cancelled with it.";

        _audit.Record(UserAuditActions.ClientDeactivated, AuditEntityTypes.Client, client.Id, summary);

        RecordTimeline(client, summary);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>
    /// Switches how this client's applicants pay: <c>B2B</c> (no upfront payment) or <c>B2C</c> (payment
    /// validated and recorded before a case is created). Recorded on the client's timeline.
    /// </summary>
    public async Task<Result<ClientResponse>> SetPaymentTypeAsync(
        Guid clientId,
        string? paymentType,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return ClientDirectory.NotFound(clientId);
        }

        if (!PaymentTypes.IsValid(paymentType))
        {
            return Result<ClientResponse>.Fail(
                AppError.Validation("paymentType", "Payment type must be B2B or B2C."));
        }

        client.ConfigurePaymentType(paymentType!, _clock.UtcNow);

        var summary = $"{client.ClientCode} payment type set to {client.PaymentType}.";

        _audit.Record(UserAuditActions.ClientUpdated, AuditEntityTypes.Client, client.Id, summary);
        RecordTimeline(client, summary);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>
    /// The item-18 portal switches: whether business partners (PRO) may register against this client, and
    /// whether such a registration is approved on the spot. An omitted switch keeps its current value, and
    /// turning registration off turns auto-approval off with it. Recorded on the client's timeline.
    /// </summary>
    public async Task<Result<ClientResponse>> SetPortalFeaturesAsync(
        Guid clientId,
        bool? enableBusinessPartners,
        bool? autoApproveBusinessPartners,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return ClientDirectory.NotFound(clientId);
        }

        client.ConfigurePortalFeatures(
            enableBusinessPartners ?? client.EnableBusinessPartners,
            autoApproveBusinessPartners ?? client.AutoApproveBusinessPartners,
            _clock.UtcNow);

        var summary = $"{client.ClientCode} portal features set: business partners "
            + $"{(client.EnableBusinessPartners ? "enabled" : "disabled")}, auto-approve "
            + $"{(client.AutoApproveBusinessPartners ? "on" : "off")}.";

        _audit.Record(UserAuditActions.ClientUpdated, AuditEntityTypes.Client, client.Id, summary);
        RecordTimeline(client, summary);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientResponse>.Ok((await _directory.ProjectAsync([client], cancellationToken))[0]);
    }

    /// <summary>
    /// Why a client may not be left without its key account manager, or null when it may. An unreachable
    /// case engine fails closed: the client keeps its owner until the engine can say nothing is in flight.
    /// </summary>
    private async Task<AppError?> OrphanBlockerAsync(string clientCode, CancellationToken cancellationToken)
    {
        var inFlight = await _cases.GetAsync(new InFlightCaseQuery(ClientCode: clientCode), cancellationToken);

        if (inFlight.IsFailure)
        {
            return inFlight.Error;
        }

        return inFlight.Value.Count == 0
            ? null
            : AppError.Create(ErrorCodes.ClientHasOpenCases,
                $"Client '{clientCode}' has {inFlight.Value.Count} case(s) in flight and cannot be left " +
                "without a key account manager. Close or hand them over first.");
    }

    /// <summary>
    /// The client's own timeline: renames, owner moves and the active flag, on the same timeline the
    /// configuration changes are recorded on, so "what happened to this client?" has one answer.
    /// </summary>
    private void RecordTimeline(Client client, string summary) =>
        _db.ConfigurationHistory.Add(ClientConfigurationHistory.Record(
            client.Id,
            ConfigurationTypes.Client,
            client.Id,
            client.ClientCode,
            fromVersion: 0,
            toVersion: 0,
            ConfigurationChangeType.ClientUpdated,
            JsonSerializer.Serialize(new
            {
                summary,
                status = client.Status.ToString(),
                kamAgentId = client.KamAgentId,
            }),
            _clock.UtcNow,
            _currentUser.SubjectName));
}

using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Sla;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

public sealed record ClientTatClockResponse(
    string Kind,
    TatUnit Unit,
    double Target,
    string WorkingWeek,
    SlaThresholds Thresholds,
    IReadOnlyList<string> PauseStages);

/// <summary>
/// The TAT agreement of one client as the client screen reads it. <see cref="IsDefault"/> says the client has
/// no agreement of its own and is running the BRD baseline, which is the state a key account manager has to
/// recognise before promising a customer anything.
/// </summary>
public sealed record ClientTatResponse(
    Guid ClientId,
    string ClientCode,
    string Name,
    bool IsDefault,
    ClientTatClockResponse CaseClock,
    ClientTatClockResponse InsufficiencyClock,
    int InsufficiencyAttempts,
    IReadOnlyList<int> AttemptDelaysDays,
    IReadOnlyList<string> FollowUpPlan,
    bool PauseWindowWhileReviewing,
    int ConfigurationVersion,
    string? Fingerprint,
    DateTimeOffset? UpdatedAt,
    string? UpdatedBy)
{
    public static ClientTatResponse From(Client client, ClientTatAgreement? row, TatAgreement agreement) => new(
        client.Id,
        client.ClientCode,
        agreement.Name,
        row is null,
        Clock(agreement.CaseClock),
        Clock(agreement.InsufficiencyClock),
        agreement.InsufficiencyAttempts,
        agreement.AttemptDelaysDays,
        agreement.ResolvedChannels.Select(channel => channel.ToString().ToLowerInvariant()).ToArray(),
        agreement.PauseWindowWhileReviewing,
        row?.ConfigurationVersion ?? client.ConfigurationVersion,
        row?.Fingerprint,
        row?.UpdatedAt,
        row?.UpdatedBy);

    private static ClientTatClockResponse Clock(TatClockRule rule) => new(
        rule.Kind.ToString(),
        rule.Unit,
        rule.Target,
        rule.Week.ToCsv(),
        rule.Thresholds,
        rule.PauseStages.Select(stage => stage.ToString()).ToArray());
}

/// <summary>
/// Reads and writes the TAT agreement of a client. Writing is a configuration change like any other: the
/// agreement is validated as a whole (a plan that does not fit its window is rejected), the client's
/// configuration version is bumped - which takes a published client back to draft until the change is
/// reviewed - and an audit line names the actor and the version.
/// </summary>
public sealed class ClientTatAdmin
{
    private const int MaxNameLength = 120;

    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly ClientAuditLog _audit;
    private readonly ICurrentUser _currentUser;
    private readonly IWorkingDayCalendar _calendar;

    public ClientTatAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        ClientAuditLog audit,
        ICurrentUser currentUser,
        IWorkingDayCalendar calendar)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
        _calendar = calendar;
    }

    /// <summary>The house baseline, on the platform's own working week.</summary>
    public TatAgreement HouseDefault => TatAgreement.Default(WorkingWeek.From(_calendar.Options));

    public async Task<Result<ClientTatResponse>> GetAsync(Guid clientId, CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(row => row.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientTatResponse>.Fail(ErrorCodes.NotFound, $"Client {clientId} does not exist.");
        }

        var row = await _db.ClientTatAgreements
            .AsNoTracking()
            .FirstOrDefaultAsync(agreement => agreement.ClientId == clientId, cancellationToken);

        return Result<ClientTatResponse>.Ok(
            ClientTatResponse.From(client, row, row?.ToAgreement() ?? HouseDefault with { CustomerId = client.ClientCode }));
    }

    /// <summary>
    /// Creates or replaces the client's agreement. Everything that can be decided about a TAT is decided here:
    /// the document is validated as a whole, the client's configuration version moves on, and the audit line
    /// records the actor and the version the promise was made at.
    /// </summary>
    public async Task<Result<ClientTatResponse>> UpsertAsync(
        Guid clientId,
        TatAgreement input,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(row => row.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientTatResponse>.Fail(ErrorCodes.NotFound, $"Client {clientId} does not exist.");
        }

        var agreement = input with
        {
            CustomerId = client.ClientCode,
            Name = string.IsNullOrWhiteSpace(input.Name) ? client.ClientCode : input.Name.Trim()[..Math.Min(input.Name.Trim().Length, MaxNameLength)],
        };

        var invalid = agreement.Validate();

        if (invalid is not null)
        {
            return Result<ClientTatResponse>.Fail(ErrorCodes.ValidationFailed, invalid);
        }

        var now = _clock.UtcNow;
        var version = client.BumpConfiguration(now);

        var row = await _db.ClientTatAgreements
            .FirstOrDefaultAsync(agreementRow => agreementRow.ClientId == clientId, cancellationToken);

        if (row is null)
        {
            row = ClientTatAgreement.Create(clientId, agreement, version, _currentUser.SubjectName, now);
            _db.ClientTatAgreements.Add(row);
        }
        else
        {
            row.Update(agreement, version, _currentUser.SubjectName, now);
        }

        _audit.Record(
            clientId,
            ClientAuditActions.TatUpdated,
            ClientAuditEntityTypes.Tat,
            $"TAT agreement '{agreement.Name}' set at configuration v{version}: " +
            $"case {agreement.CaseClock.Target} {agreement.CaseClock.Unit.Label()}, " +
            $"insufficiency {agreement.InsufficiencyClock.Target} {agreement.InsufficiencyClock.Unit.Label()}, " +
            $"{agreement.InsufficiencyAttempts} follow-up attempts.",
            version,
            entityId: "tat",
            entityLabel: agreement.Name,
            detailJson: agreement.ToJson());

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientTatResponse>.Ok(ClientTatResponse.From(client, row, agreement));
    }

    /// <summary>Withdraws the agreement: the client goes back to the house baseline.</summary>
    public async Task<Result<ClientTatResponse>> ResetAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(row => row.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientTatResponse>.Fail(ErrorCodes.NotFound, $"Client {clientId} does not exist.");
        }

        var row = await _db.ClientTatAgreements
            .FirstOrDefaultAsync(agreement => agreement.ClientId == clientId, cancellationToken);

        if (row is null)
        {
            return Result<ClientTatResponse>.Fail(ErrorCodes.NotFound,
                $"Client {client.ClientCode} has no TAT agreement of its own.");
        }

        var now = _clock.UtcNow;
        var version = client.BumpConfiguration(now);

        _db.ClientTatAgreements.Remove(row);

        _audit.Record(
            clientId,
            ClientAuditActions.TatReset,
            ClientAuditEntityTypes.Tat,
            $"TAT agreement withdrawn at configuration v{version}; the client runs the house baseline.",
            version,
            entityId: "tat");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientTatResponse>.Ok(
            ClientTatResponse.From(client, null, HouseDefault with { CustomerId = client.ClientCode }));
    }

    /// <summary>
    /// The read the clocks make. It answers the house baseline for a client that never authored one, so an
    /// engine never has to decide what "no agreement" means, and it reports the client code as the key.
    /// </summary>
    public async Task<Result<TatAgreement>> ResolveAsync(
        string clientCode,
        CancellationToken cancellationToken = default)
    {
        var key = Client.Normalize(clientCode);

        if (key.Length == 0)
        {
            return Result<TatAgreement>.Fail(ErrorCodes.ValidationFailed, "A client code is required.");
        }

        var client = await _db.Clients
            .AsNoTracking()
            .FirstOrDefaultAsync(row => row.ClientCodeNormalized == key, cancellationToken);

        if (client is null)
        {
            return Result<TatAgreement>.Fail(ErrorCodes.NotFound, $"Client '{key}' does not exist.");
        }

        var row = await _db.ClientTatAgreements
            .AsNoTracking()
            .FirstOrDefaultAsync(agreement => agreement.ClientId == client.Id, cancellationToken);

        var agreement = (row?.ToAgreement() ?? HouseDefault) with
        {
            CustomerId = client.ClientCode,
            ConfigurationVersion = row?.ConfigurationVersion ?? client.ConfigurationVersion,
        };

        return Result<TatAgreement>.Ok(agreement);
    }
}

using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>The issue form: a code (left empty to let the platform generate one) and an optional label.</summary>
public sealed record IssueReferenceCodeRequest(string? Code = null, string? Label = null);

public sealed record ClientReferenceCodeResponse(
    Guid Id,
    string Code,
    string? Label,
    bool IsActive,
    int UseCount,
    DateTimeOffset CreatedAt,
    string CreatedBy,
    DateTimeOffset? RevokedAt,
    DateTimeOffset? LastUsedAt);

/// <summary>
/// The client's reference codes (roadmap item 18): the codes a client hands to its business partners for
/// reference-based registration. Issuing a code is what makes the client's
/// <c>EnableReferenceBasedRegistration</c> switch mean something - <see cref="CorporateRegistration"/> redeems
/// the code and binds the partner to the client that issued it.
/// </summary>
public sealed class ClientReferenceCodeAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;

    public ClientReferenceCodeAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        UserAuditLog audit,
        ICurrentUser currentUser)
    {
        _db = db;
        _clock = clock;
        _audit = audit;
        _currentUser = currentUser;
    }

    /// <summary>The client's codes, active first and newest first inside each group.</summary>
    public async Task<Result<IReadOnlyList<ClientReferenceCodeResponse>>> ListAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.ClientReferenceCodes.AsNoTracking()
            .Where(row => row.ClientId == clientId)
            .OrderByDescending(row => row.IsActive)
            .ThenByDescending(row => row.CreatedAt)
            .ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<ClientReferenceCodeResponse>>.Ok(rows.Select(Project).ToArray());
    }

    public async Task<Result<ClientReferenceCodeResponse>> IssueAsync(
        Guid clientId,
        IssueReferenceCodeRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<ClientReferenceCodeResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        var errors = new Dictionary<string, string[]>();

        if (!string.IsNullOrWhiteSpace(request.Code) && !ClientReferenceCode.IsValidCode(request.Code))
        {
            errors["code"] = [$"A reference code of {ClientReferenceCode.MinCodeLength}-" +
                $"{ClientReferenceCode.MaxCodeLength} letters, digits, '-' or '_' is required."];
        }

        if (request.Label is { } label && label.Trim().Length > ClientReferenceCode.MaxLabelLength)
        {
            errors["label"] = [$"A label cannot be longer than {ClientReferenceCode.MaxLabelLength} characters."];
        }

        if (errors.Count > 0)
        {
            return Result<ClientReferenceCodeResponse>.Fail(AppError.Validation(errors));
        }

        var code = string.IsNullOrWhiteSpace(request.Code)
            ? ClientReferenceCode.Generate()
            : ClientReferenceCode.Normalise(request.Code);

        if (await _db.ClientReferenceCodes.AnyAsync(row => row.Code == code, cancellationToken))
        {
            return Result<ClientReferenceCodeResponse>.Fail(ErrorCodes.ReferenceCodeExists,
                $"The reference code '{code}' is already issued; codes are unique platform-wide.");
        }

        var entity = ClientReferenceCode.Issue(
            clientId, code, request.Label, _currentUser.SubjectName, _clock.UtcNow);

        _db.ClientReferenceCodes.Add(entity);

        _audit.Record(UserAuditActions.ClientReferenceCodeIssued, AuditEntityTypes.Client, clientId,
            $"Reference code '{entity.Code}' issued for {client.ClientCode}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientReferenceCodeResponse>.Ok(Project(entity));
    }

    /// <summary>
    /// Revokes a code so the registration form stops accepting it. A code that is already revoked answers with
    /// its unchanged row - revocation is a state, not an event to count.
    /// </summary>
    public async Task<Result<ClientReferenceCodeResponse>> RevokeAsync(
        Guid clientId,
        Guid codeId,
        CancellationToken cancellationToken = default)
    {
        var row = await _db.ClientReferenceCodes
            .FirstOrDefaultAsync(entity => entity.Id == codeId && entity.ClientId == clientId, cancellationToken);

        if (row is null)
        {
            return Result<ClientReferenceCodeResponse>.Fail(ErrorCodes.ReferenceCodeNotFound,
                $"Client {clientId} has no reference code {codeId}.");
        }

        if (!row.IsActive)
        {
            return Result<ClientReferenceCodeResponse>.Ok(Project(row));
        }

        row.Revoke(_clock.UtcNow);

        _audit.Record(UserAuditActions.ClientReferenceCodeRevoked, AuditEntityTypes.Client, clientId,
            $"Reference code '{row.Code}' revoked.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientReferenceCodeResponse>.Ok(Project(row));
    }

    private static ClientReferenceCodeResponse Project(ClientReferenceCode row) => new(
        row.Id,
        row.Code,
        row.Label,
        row.IsActive,
        row.UseCount,
        row.CreatedAt,
        row.CreatedBy,
        row.RevokedAt,
        row.LastUsedAt);
}

using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

public sealed record AddCheckKeywordRequest(string? CheckCode, string? Keyword, string? Language = null);

public sealed record CheckKeywordResponse(
    Guid Id,
    string CheckCode,
    string Keyword,
    string Language,
    DateTimeOffset CreatedAt,
    string CreatedBy);

/// <summary>One keyword match: which check the applicant's words pointed at, and why.</summary>
public sealed record CheckKeywordMatch(string CheckCode, string Keyword);

/// <summary>
/// The client's check vocabulary (D5). It exists so an applicant's free text ("I need my degree attested")
/// can be turned into check codes without a global vocabulary that would collide across clients.
/// <para>
/// Adding a keyword proves the client actually runs that check, because a keyword that maps to nothing is
/// a configuration error the client screen should show - not a silence the intake has to guess about.
/// </para>
/// </summary>
public sealed class CheckKeywordAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly UserAuditLog _audit;
    private readonly ICurrentUser _currentUser;

    public CheckKeywordAdmin(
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

    public async Task<Result<IReadOnlyList<CheckKeywordResponse>>> ListAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var rows = await _db.ClientCheckKeywords.AsNoTracking()
            .Where(row => row.ClientId == clientId)
            .OrderBy(row => row.CheckCode)
            .ThenBy(row => row.KeywordNormalized)
            .ToArrayAsync(cancellationToken);

        return Result<IReadOnlyList<CheckKeywordResponse>>.Ok(rows.Select(Project).ToArray());
    }

    public async Task<Result<CheckKeywordResponse>> AddAsync(
        Guid clientId,
        AddCheckKeywordRequest request,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return Result<CheckKeywordResponse>.Fail(ErrorCodes.ClientNotFound,
                $"Client {clientId} does not exist.");
        }

        if (!ClientCheckKeyword.IsValidKeyword(request.Keyword))
        {
            return Result<CheckKeywordResponse>.Fail(AppError.Validation(
                nameof(request.Keyword),
                $"A keyword of 1-{ClientCheckKeyword.MaxKeywordLength} characters is required."));
        }

        var checkCode = CoreCheckDefinition.Normalize(request.CheckCode);

        var adopted = await _db.ClientCheckDefinitions.AsNoTracking()
            .AnyAsync(row => row.ClientId == clientId
                && row.CheckCode == checkCode
                && row.Status == ConfigurationStatus.Active, cancellationToken);

        if (!adopted)
        {
            return Result<CheckKeywordResponse>.Fail(ErrorCodes.CheckNotConfigured,
                $"Client '{client.ClientCode}' has not adopted check '{checkCode}', " +
                "so no keyword can point at it.");
        }

        var normalized = ClientCheckKeyword.Normalize(request.Keyword);

        if (await _db.ClientCheckKeywords.AnyAsync(
                row => row.ClientId == clientId && row.KeywordNormalized == normalized, cancellationToken))
        {
            return Result<CheckKeywordResponse>.Fail(ErrorCodes.CheckKeywordExists,
                $"Client '{client.ClientCode}' already maps '{request.Keyword}' to a check.");
        }

        var keyword = ClientCheckKeyword.Add(
            clientId, checkCode, request.Keyword!, request.Language, _currentUser.SubjectName, _clock.UtcNow);

        _db.ClientCheckKeywords.Add(keyword);

        _audit.Record(UserAuditActions.CheckKeywordAdded, AuditEntityTypes.Client, clientId,
            $"{client.ClientCode} maps '{keyword.Keyword}' to check '{keyword.CheckCode}'.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result<CheckKeywordResponse>.Ok(Project(keyword));
    }

    public async Task<Result> RemoveAsync(
        Guid clientId,
        string keyword,
        CancellationToken cancellationToken = default)
    {
        var normalized = ClientCheckKeyword.Normalize(keyword);

        var row = await _db.ClientCheckKeywords.FirstOrDefaultAsync(
            entity => entity.ClientId == clientId && entity.KeywordNormalized == normalized,
            cancellationToken);

        if (row is null)
        {
            return Result.Fail(ErrorCodes.CheckKeywordNotFound,
                $"Client {clientId} has no keyword '{keyword}'.");
        }

        _db.ClientCheckKeywords.Remove(row);

        _audit.Record(UserAuditActions.CheckKeywordRemoved, AuditEntityTypes.Client, clientId,
            $"Keyword '{row.Keyword}' removed from client {clientId}.");

        await _db.SaveChangesAsync(cancellationToken);

        return Result.Ok();
    }

    /// <summary>
    /// Turns an applicant's free text into the checks it names. The longest keyword wins first, so
    /// "degree attestation" is not also reported as "degree"; the caller receives distinct check codes.
    /// </summary>
    public async Task<IReadOnlyList<CheckKeywordMatch>> ResolveAsync(
        Guid clientId,
        string? freeText,
        CancellationToken cancellationToken = default)
    {
        var text = ClientCheckKeyword.Normalize(freeText);

        if (text.Length == 0)
        {
            return [];
        }

        var rows = await _db.ClientCheckKeywords.AsNoTracking()
            .Where(row => row.ClientId == clientId)
            .ToArrayAsync(cancellationToken);

        return rows
            .Where(row => text.Contains(row.KeywordNormalized, StringComparison.Ordinal))
            .OrderByDescending(row => row.KeywordNormalized.Length)
            .Select(row => new CheckKeywordMatch(row.CheckCode, row.Keyword))
            .DistinctBy(match => match.CheckCode, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static CheckKeywordResponse Project(ClientCheckKeyword row) => new(
        row.Id, row.CheckCode, row.Keyword, row.Language, row.CreatedAt, row.CreatedBy);
}

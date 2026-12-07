using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.OptimumCore.Application.Clients;
using OptimaFY.OptimumCore.Application.Definitions;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Intake;

/// <summary>
/// What CaseEngine asks before it starts a case: "which checks would this client run, at which version, with
/// which schema, and what does it cost?" Every member is optional except the client code, so the same call
/// serves the portal's package screen, an applicant's free-text request and a KAM adding an extra check.
/// </summary>
public sealed record IntakeResolveRequest(
    string? ClientCode,
    string? PackageCode = null,
    IReadOnlyList<string>? RequestedChecks = null,
    IReadOnlyList<string>? SelectedOptionalChecks = null,
    string? FreeText = null,
    string? Locale = null);

/// <summary>
/// One check the case will run, with everything the executor needs: the frozen schema to validate the
/// applicant's documents against (D2 - no validation round trip), the family to report under, and the
/// package terms that priced it.
/// </summary>
public sealed record ResolvedCheck(
    string CheckCode,
    string CheckNameEn,
    string? CheckNameAr,
    string Family,
    int Version,
    string Fingerprint,
    bool IsOptional,
    decimal? UnitCost,
    bool InPackage,
    string DefinitionJson);

/// <summary>The answer a resolve gives. <see cref="QuoteTotal"/> is the package price plus selected extras.</summary>
public sealed record IntakeResolution(
    string ClientCode,
    string? PackageCode,
    int? PackageVersion,
    string? PackageFingerprint,
    decimal PackagePrice,
    string Currency,
    IReadOnlyList<ResolvedCheck> Checks,
    decimal QuoteTotal,
    IReadOnlyList<CheckKeywordMatch> MatchedKeywords);

/// <summary>
/// The one cross-service read of the new pipeline (D2): read-only, cacheable and <em>fails closed</em>.
/// A resolve that cannot name the checks is a refusal to start the case, never a case that runs with none -
/// which is exactly what makes the 1..N pipeline safe to deploy next to the old three-spoke path.
/// </summary>
public sealed class IntakeResolver
{
    private readonly OptimumCoreDbContext _db;
    private readonly ClientConfigurationReader _configuration;
    private readonly CheckKeywordAdmin _keywords;

    public IntakeResolver(
        OptimumCoreDbContext db,
        ClientConfigurationReader configuration,
        CheckKeywordAdmin keywords)
    {
        _db = db;
        _configuration = configuration;
        _keywords = keywords;
    }

    /// <summary>
    /// Resolves one intake. The order is deliberate: client, readiness, package, selection, price - so the
    /// answer names a reason before it names a check, and a client that cannot run a case is refused before
    /// any pricing arithmetic happens.
    /// </summary>
    public async Task<Result<IntakeResolution>> ResolveAsync(
        IntakeResolveRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.ClientCode))
        {
            return Result<IntakeResolution>.Fail(
                ErrorCodes.ValidationFailed, "A client code is required.");
        }

        var folded = Client.Normalize(request.ClientCode);

        var client = await _db.Clients.AsNoTracking()
            .FirstOrDefaultAsync(entity => entity.ClientCodeNormalized == folded, cancellationToken);

        if (client is null)
        {
            return Result<IntakeResolution>.Fail(ErrorCodes.ClientNotFound,
                $"Client '{folded}' does not exist.");
        }

        if (!client.IsActive)
        {
            return Result<IntakeResolution>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated and cannot receive cases.");
        }

        var configuration = await _configuration.GetConfigurationForClientCodeAsync(
            client.ClientCode, cancellationToken);

        if (configuration.IsFailure)
        {
            return Result<IntakeResolution>.Fail(configuration.Error!);
        }

        if (!configuration.Value.IsReady)
        {
            var missing = configuration.Value.Missing.Count > 0
                ? string.Join(", ", configuration.Value.Missing)
                : "configuration";

            return Result<IntakeResolution>.Fail(ErrorCodes.ClientNotReady,
                $"Client '{client.ClientCode}' is not ready for cases (missing: {missing}).");
        }

        var packageCopy = await _db.ClientCheckPackages.AsNoTracking()
            .Where(row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active)
            .OrderByDescending(row => row.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(request.PackageCode))
        {
            var wanted = CoreCheckPackage.Normalize(request.PackageCode);

            if (packageCopy is null
                || !string.Equals(packageCopy.PackageCode, wanted, StringComparison.OrdinalIgnoreCase))
            {
                return Result<IntakeResolution>.Fail(ErrorCodes.PackageNotConfigured,
                    packageCopy is null
                        ? $"Client '{client.ClientCode}' has not adopted a package, so '{wanted}' cannot be resolved."
                        : $"Client '{client.ClientCode}' runs package '{packageCopy.PackageCode}', not '{wanted}'.");
            }
        }

        var schema = packageCopy is null ? null : CheckPackageSchema.Parse(packageCopy.DefinitionJson);

        var copies = await _db.ClientCheckDefinitions.AsNoTracking()
            .Where(row => row.ClientId == client.Id && row.Status == ConfigurationStatus.Active)
            .OrderBy(row => row.CheckCode)
            .ToArrayAsync(cancellationToken);

        var selection = await SelectAsync(
            client.Id, request, schema, copies.Select(copy => copy.CheckCode).ToArray(), cancellationToken);

        if (selection.IsFailure)
        {
            return Result<IntakeResolution>.Fail(selection.Error!);
        }

        var resolved = new List<ResolvedCheck>(selection.Value.Count);

        foreach (var checkCode in selection.Value)
        {
            var copy = copies.FirstOrDefault(row =>
                string.Equals(row.CheckCode, checkCode, StringComparison.OrdinalIgnoreCase));

            if (copy is null)
            {
                return Result<IntakeResolution>.Fail(ErrorCodes.IntakeCheckUnresolved,
                    $"Check '{checkCode}' is not part of client '{client.ClientCode}'s configuration.");
            }

            var member = schema?.Checks.FirstOrDefault(entry =>
                string.Equals(entry.CheckCode, checkCode, StringComparison.OrdinalIgnoreCase));

            resolved.Add(new ResolvedCheck(
                copy.CheckCode,
                copy.CheckNameEn,
                copy.CheckNameAr,
                string.IsNullOrWhiteSpace(copy.Family)
                    ? CheckFamily.FromCheckCode(copy.CheckCode)
                    : copy.Family,
                copy.SourceVersion,
                WorkflowDefinitionRules.Fingerprint(copy.DefinitionJson),
                member?.IsOptional ?? false,
                member?.UnitCost,
                InPackage: member is not null,
                copy.DefinitionJson));
        }

        var price = packageCopy?.Price ?? 0m;
        var total = price + resolved
            .Where(check => check.IsOptional && check.InPackage && check.UnitCost is not null)
            .Sum(check => check.UnitCost!.Value);

        return Result<IntakeResolution>.Ok(new IntakeResolution(
            client.ClientCode,
            packageCopy?.PackageCode,
            packageCopy?.SourceVersion,
            packageCopy is null ? null : WorkflowDefinitionRules.Fingerprint(packageCopy.DefinitionJson),
            price,
            packageCopy?.Currency ?? string.Empty,
            resolved,
            total,
            await _keywords.ResolveAsync(client.Id, request.FreeText, cancellationToken)));
    }

    /// <summary>
    /// Which checks this intake runs. Explicit request wins; otherwise the package's required members plus
    /// the optional ones the applicant selected; otherwise - for a client with no package yet - everything
    /// the client adopted, which is the behaviour the three-spoke pipeline had.
    /// </summary>
    private async Task<Result<IReadOnlyList<string>>> SelectAsync(
        Guid clientId,
        IntakeResolveRequest request,
        CheckPackageSchema? schema,
        IReadOnlyList<string> adoptedCheckCodes,
        CancellationToken cancellationToken)
    {
        var selected = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? code)
        {
            var normalized = CoreCheckDefinition.Normalize(code);

            if (normalized.Length > 0 && seen.Add(normalized))
            {
                selected.Add(normalized);
            }
        }

        var requested = (request.RequestedChecks ?? [])
            .Select(CoreCheckDefinition.Normalize)
            .Where(code => code.Length > 0)
            .ToArray();

        if (requested.Distinct(StringComparer.OrdinalIgnoreCase).Count() != requested.Length)
        {
            return Result<IReadOnlyList<string>>.Fail(ErrorCodes.IntakeDuplicateCheck,
                "The intake names the same check twice.");
        }

        if (requested.Length > 0)
        {
            foreach (var code in requested)
            {
                if (!adoptedCheckCodes.Contains(code, StringComparer.OrdinalIgnoreCase))
                {
                    return Result<IReadOnlyList<string>>.Fail(ErrorCodes.IntakeCheckUnresolved,
                        $"Check '{code}' is neither in the client's package nor adopted by the client.");
                }

                Add(code);
            }

            return Result<IReadOnlyList<string>>.Ok(selected);
        }

        if (schema is not null)
        {
            var optionalSelected = (request.SelectedOptionalChecks ?? [])
                .Select(CoreCheckDefinition.Normalize)
                .Where(code => code.Length > 0)
                .ToArray();

            var unknownOptional = optionalSelected
                .Where(code => !schema.Checks.Any(member =>
                    member.IsOptional
                    && string.Equals(member.CheckCode, code, StringComparison.OrdinalIgnoreCase)))
                .ToArray();

            if (unknownOptional.Length > 0)
            {
                return Result<IReadOnlyList<string>>.Fail(ErrorCodes.IntakeCheckUnresolved,
                    $"Optional check(s) {string.Join(", ", unknownOptional)} are not optional members " +
                    $"of package '{schema.Code}'.");
            }

            foreach (var code in schema.RequiredCheckCodes)
            {
                Add(code);
            }

            foreach (var code in optionalSelected)
            {
                Add(code);
            }
        }
        else
        {
            foreach (var code in adoptedCheckCodes)
            {
                Add(code);
            }
        }

        // Keyword matches are the applicant asking for something extra in their own words (P4, D5).
        foreach (var match in await _keywords.ResolveAsync(clientId, request.FreeText, cancellationToken))
        {
            Add(match.CheckCode);
        }

        return selected.Count == 0
            ? Result<IReadOnlyList<string>>.Fail(ErrorCodes.ClientNotReady,
                "The intake resolved to no checks; a case can never start with none.")
            : Result<IReadOnlyList<string>>.Ok(selected);
    }
}

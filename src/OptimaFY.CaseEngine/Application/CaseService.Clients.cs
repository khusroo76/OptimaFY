using Microsoft.EntityFrameworkCore;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.CaseEngine.Clients;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.StateMachine;

namespace OptimaFY.CaseEngine.Application;

/// <summary>
/// The two questions OptimumCore asks CaseEngine, and the one command it sends. They live here because
/// CaseEngine owns case state: a projection of it in the client master could be seconds stale, and both
/// callers of these answers are guards that must not be wrong.
/// </summary>
public sealed partial class CaseService
{
    /// <summary>The narrow projection the in-flight guards need; the aggregate is not loaded for it.</summary>
    private sealed record OpenCaseRow(
        Guid Id,
        string ReferenceNumber,
        string? CustomerId,
        CaseStage Stage,
        string? DefinitionId,
        int? DefinitionVersion,
        string? ConfigurationJson);

    /// <summary>
    /// The in-flight cases matching a filter. "In flight" is <see cref="CaseStateMachine.IsInFlight"/>:
    /// everything that has not reached a terminal stage.
    /// <para>
    /// A case that was never pinned counts as a match for any definition filter, because nothing can
    /// prove which definition it runs. That is deliberately conservative: it keeps a legacy case inside
    /// the retire guard instead of letting it slip through.
    /// </para>
    /// </summary>
    public async Task<InFlightCaseSummary> GetInFlightAsync(
        InFlightCaseQuery query,
        CancellationToken cancellationToken = default)
    {
        var open = _db.Cases.AsNoTracking()
            .Where(file => file.Stage != CaseStage.Finalised
                && file.Stage != CaseStage.HandedToQa
                && file.Stage != CaseStage.Cancelled);

        // The client filter is translated, so the orphan guard never scans the whole case table.
        if (!string.IsNullOrWhiteSpace(query.ClientCode))
        {
            var folded = query.ClientCode.Trim().ToUpperInvariant();

            open = open.Where(file => file.CustomerId != null && file.CustomerId.ToUpper() == folded);
        }

        var rows = await open
            .Select(file => new OpenCaseRow(
                file.Id,
                file.ReferenceNumber,
                file.CustomerId,
                file.Stage,
                file.ConfigurationDefinitionId,
                file.ConfigurationVersion,
                file.ConfigurationJson))
            .ToArrayAsync(cancellationToken);

        IEnumerable<InFlightCase> cases = rows.Select(ToInFlight);

        if (!string.IsNullOrWhiteSpace(query.DefinitionId))
        {
            var definitionId = query.DefinitionId.Trim();

            cases = cases.Where(item => !item.IsPinned
                || string.Equals(item.DefinitionId, definitionId, StringComparison.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(query.CheckCode))
        {
            var checkCode = query.CheckCode.Trim();

            cases = cases.Where(item => !item.IsPinned
                || item.CheckCodes.Any(code => string.Equals(code, checkCode, StringComparison.OrdinalIgnoreCase)));
        }

        return new InFlightCaseSummary(cases.ToArray());
    }

    /// <summary>
    /// The client's case counts. Every case counts toward the total; in flight is the terminal-stage guard
    /// <see cref="GetInFlightAsync"/> uses, so the two counters can never disagree about a case.
    /// </summary>
    public async Task<ClientCaseCount> GetClientCaseCountsAsync(
        string clientCode,
        CancellationToken cancellationToken = default)
    {
        var folded = clientCode.Trim().ToUpperInvariant();

        var total = await _db.Cases.AsNoTracking()
            .CountAsync(file => file.CustomerId != null && file.CustomerId.ToUpper() == folded, cancellationToken);

        var inFlight = await _db.Cases.AsNoTracking()
            .CountAsync(
                file => file.CustomerId != null
                    && file.CustomerId.ToUpper() == folded
                    && file.Stage != CaseStage.Finalised
                    && file.Stage != CaseStage.HandedToQa
                    && file.Stage != CaseStage.Cancelled,
                cancellationToken);

        return new ClientCaseCount(total, inFlight);
    }

    private static InFlightCase ToInFlight(OpenCaseRow row)
    {
        var pinned = CaseConfigurationSnapshot.FromJson(row.ConfigurationJson);

        return new InFlightCase(
            row.Id,
            row.ReferenceNumber,
            row.CustomerId,
            row.Stage,
            row.DefinitionId ?? pinned?.DefinitionId,
            row.DefinitionVersion ?? pinned?.DefinitionVersion,
            pinned?.CheckCodes ?? [],
            IsPinned: pinned is not null);
    }

    /// <summary>
    /// Cancels every in-flight case of a client. OptimumCore calls this before it deactivates the
    /// client: a client that may not receive cases must not keep running them either.
    /// <para>
    /// If one case refuses to cancel the call fails, because a partially deactivated client is exactly
    /// the state this guard exists to prevent.
    /// </para>
    /// </summary>
    public async Task<Result<ClientDeactivationResult>> DeactivateClientAsync(
        string clientCode,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientCode))
        {
            return Result<ClientDeactivationResult>.Fail(
                ErrorCodes.ValidationFailed, "A client code is required.");
        }

        var code = clientCode.Trim();
        var folded = code.ToUpperInvariant();

        var files = await _db.Cases
            .Include(file => file.Checks)
            .Where(file => file.CustomerId != null
                && file.CustomerId.ToUpper() == folded
                && file.Stage != CaseStage.Finalised
                && file.Stage != CaseStage.HandedToQa
                && file.Stage != CaseStage.Cancelled)
            .ToArrayAsync(cancellationToken);

        var now = _clock.UtcNow;

        var effectiveReason = string.IsNullOrWhiteSpace(reason)
            ? $"Client {code} was deactivated, so the case was closed with it."
            : reason.Trim();

        var cancelled = new List<Guid>(files.Length);
        var refused = new List<string>();

        foreach (var file in files)
        {
            if (file.Cancel(effectiveReason, CaseActor.System, now).IsFailure)
            {
                refused.Add(file.ReferenceNumber);
                continue;
            }

            await CommitAsync(file, EventContext.System, cancellationToken);
            cancelled.Add(file.Id);
        }

        if (refused.Count > 0)
        {
            return Result<ClientDeactivationResult>.Fail(ErrorCodes.Conflict,
                $"{refused.Count} case(s) could not be cancelled ({string.Join(", ", refused)}); " +
                "the client was left active.");
        }

        return Result<ClientDeactivationResult>.Ok(
            new ClientDeactivationResult(code, cancelled.Count, cancelled));
    }

    /// <summary>
    /// Reads the client's configuration and turns it into the snapshot the case is pinned to. A case
    /// with no client code runs on the platform defaults: there is nothing to pin and no client to
    /// refuse it. A case that names a client is refused unless that client is active and complete,
    /// which is what makes <c>ready</c> in the client master mean something.
    /// </summary>
    private async Task<Result<CaseConfigurationSnapshot?>> ResolveConfigurationAsync(
        CaseFile file,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(file.CustomerId))
        {
            return Result<CaseConfigurationSnapshot?>.Ok(null);
        }

        var lookup = await _configurations.LookupAsync(file.CustomerId, cancellationToken);

        switch (lookup.Status)
        {
            case ClientConfigurationLookupStatus.NotFound:
                return Result<CaseConfigurationSnapshot?>.Fail(
                    ErrorCodes.ClientNotFound,
                    lookup.Message ?? $"Client '{file.CustomerId}' does not exist.");

            case ClientConfigurationLookupStatus.Unavailable:
                // Fail closed: a case must not start under a configuration that could not be read.
                return Result<CaseConfigurationSnapshot?>.Fail(
                    ErrorCodes.DependencyUnavailable,
                    lookup.Message ?? "The client master could not be reached.");
        }

        var configuration = lookup.Configuration!;

        if (!configuration.IsActive)
        {
            return Result<CaseConfigurationSnapshot?>.Fail(ErrorCodes.ClientInactive,
                $"Client '{configuration.ClientCode}' is deactivated and cannot start new cases.");
        }

        if (!configuration.IsReady || configuration.Caseflow is null)
        {
            var missing = configuration.Missing is { Count: > 0 } reasons
                ? string.Join(", ", reasons)
                : "configuration";

            return Result<CaseConfigurationSnapshot?>.Fail(ErrorCodes.ClientNotReady,
                $"Client '{configuration.ClientCode}' is not ready for cases (missing: {missing}).");
        }

        var snapshot = new CaseConfigurationSnapshot(
            configuration.ClientCode,
            configuration.Caseflow.DefinitionId,
            configuration.Caseflow.Version,
            configuration.Caseflow.Fingerprint,
            configuration.AdoptedChecks
                .Select(check => new CaseCheckSnapshot(
                    check.CheckCode, check.Version, check.Fingerprint, check.Family,
                    check.IsOptional, check.UnitCost))
                .ToArray(),
            _clock.UtcNow)
        {
            Package = configuration.Package is null
                ? null
                : new CasePackageSnapshot(
                    configuration.Package.PackageCode,
                    configuration.Package.Version,
                    configuration.Package.Fingerprint,
                    configuration.Package.Price,
                    configuration.Package.Currency),
        };

        _logger.LogInformation(
            "Case {Reference} pinned to workflow {DefinitionId} v{Version} with checks {Checks}",
            file.ReferenceNumber, snapshot.DefinitionId, snapshot.DefinitionVersion,
            string.Join(", ", snapshot.CheckCodes));

        return Result<CaseConfigurationSnapshot?>.Ok(snapshot);
    }
}

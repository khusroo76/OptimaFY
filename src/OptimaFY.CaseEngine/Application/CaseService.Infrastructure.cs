using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Workflows;

namespace OptimaFY.CaseEngine.Application;

/// <summary>Persistence, reference numbering and workflow side effects for <see cref="CaseService"/>.</summary>
public sealed partial class CaseService
{
    /// <summary>
    /// MMYYYY-{SHORT}-000001: the month and year, the customer's short name (<c>Client.ClientCode</c>, or
    /// <c>GEN</c> when a case carries no customer) and the year-scoped sequence. The counter resets on
    /// 1 January; a lost concurrency race is retried against the fresh row rather than handing out a
    /// duplicate reference.
    /// </summary>
    private async Task<string> NextReferenceNumberAsync(
        DateTimeOffset now,
        string? customerCode,
        CancellationToken cancellationToken)
    {
        var shortName = string.IsNullOrWhiteSpace(customerCode)
            ? "GEN"
            : customerCode.Trim().ToUpperInvariant();

        var prefix = $"{now:MMyyyy}-{shortName}-";

        const int maxAttempts = 5;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var counter = await _db.CaseReferenceCounters
                    .FirstOrDefaultAsync(row => row.Year == now.Year, cancellationToken);

                if (counter is null)
                {
                    counter = CaseReferenceCounter.Open(now.Year, now);
                    counter.Advance(now);
                    _db.CaseReferenceCounters.Add(counter);
                }
                else
                {
                    counter.Advance(now);
                }

                await _db.SaveChangesAsync(cancellationToken);

                return prefix + counter.LastNumber.ToString("D6");
            }
            catch (Exception exception) when (
                attempt < maxAttempts && exception is DbUpdateException or DbUpdateConcurrencyException)
            {
                // Another request took the same number: drop the tracked copy and read the fresh row.
                _db.ChangeTracker.Clear();
                await Task.Delay(20 * attempt, cancellationToken);
            }
        }
    }

    /// <summary>Writes the aggregate and its outbox events in one transaction.</summary>
    private async Task CommitAsync(CaseFile file, EventContext context, CancellationToken cancellationToken)
    {
        foreach (var pending in file.PendingEvents.ToArray())
        {
            _db.Enqueue(pending.Topic, pending.EventType, pending.Payload, _clock.UtcNow, context, file.Id);
        }

        file.ClearPendingEvents();

        await _db.SaveChangesAsync(cancellationToken);
    }

    private EventContext ActorContext() => new(
        CorrelationId: System.Diagnostics.Activity.Current?.Id,
        ActorId: _currentUser.SubjectName,
        ActorRole: _currentUser.Actor.ToString());

    private async Task TryStartWorkflowAsync(
        string definitionId,
        CaseFile file,
        CancellationToken cancellationToken)
    {
        if (!_workflows.IsEnabled)
        {
            return;
        }

        try
        {
            await _workflows.StartAsync(
                definitionId,
                new Dictionary<string, object>
                {
                    ["caseId"] = file.Id.ToString(),
                    ["referenceNumber"] = file.ReferenceNumber,
                    ["stage"] = file.Stage.ToString(),
                    ["ownerAgentId"] = file.OwnerAgentId ?? string.Empty,
                },
                file.Id.ToString(),
                cancellationToken);
        }
        catch (Exception exception)
        {
            // The case is already committed; a missing BPM engine must never block the business flow.
            _logger.LogWarning(exception,
                "Workflow {DefinitionId} could not be started for case {CaseId}; continuing without it",
                definitionId, file.Id);
        }
    }

    private static Dictionary<string, string[]> Validate(SubmitCaseRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.ApplicantId))
        {
            errors[nameof(request.ApplicantId)] = ["Applicant id is required."];
        }

        if (string.IsNullOrWhiteSpace(request.ApplicantName))
        {
            errors[nameof(request.ApplicantName)] = ["Applicant name is required."];
        }

        if (string.IsNullOrWhiteSpace(request.ApplicantEmail) || !request.ApplicantEmail.Contains('@'))
        {
            errors[nameof(request.ApplicantEmail)] = ["A valid applicant email is required."];
        }

        if (request.CustomerId is { Length: > 64 })
        {
            errors[nameof(request.CustomerId)] = ["A customer key cannot be longer than 64 characters."];
        }

        if (request.ApplicantPhone is { Length: > 32 })
        {
            errors[nameof(request.ApplicantPhone)] = ["An applicant phone number cannot be longer than 32 characters."];
        }

        return errors;
    }
}

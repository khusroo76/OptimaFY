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
    /// <summary>FY-yyMMdd-00001: readable for agents, stable for the applicant's emails.</summary>
    private async Task<string> NextReferenceNumberAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var prefix = $"FY-{now:yyMMdd}-";

        var lastReference = await _db.Cases
            .Where(file => file.ReferenceNumber.StartsWith(prefix))
            .OrderByDescending(file => file.ReferenceNumber)
            .Select(file => file.ReferenceNumber)
            .FirstOrDefaultAsync(cancellationToken);

        var next = lastReference is null
            ? 1
            : int.TryParse(lastReference[prefix.Length..], out var parsed) ? parsed + 1 : 1;

        return prefix + next.ToString("D5");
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

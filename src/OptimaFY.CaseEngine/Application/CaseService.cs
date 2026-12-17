using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.CaseEngine.Cases;
using OptimaFY.CaseEngine.Clients;
using OptimaFY.CaseEngine.Contracts;
using OptimaFY.CaseEngine.Persistence;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Domain.Cases;
using OptimaFY.Core.Domain.Spokes;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.Core.Workflows;

namespace OptimaFY.CaseEngine.Application;

public sealed class AssignmentOptions
{
    public const string SectionName = "Assignment";

    /// <summary>Auto-assign on submission (BRD: lowest open caseload; the roster lives in Identity).</summary>
    public bool AutoAssign { get; set; } = true;

    /// <summary>Agent used while the Identity roster is not wired; never used when a roster exists.</summary>
    public string? DefaultAgentId { get; set; }
}

/// <summary>
/// Application service for the case aggregate. Every mutation follows the same contract:
/// change the aggregate, write its events into the outbox, commit once, then (optionally) start
/// the BPM workflow. A failed workflow start never rolls back a committed case change.
/// </summary>
public sealed partial class CaseService
{
    private readonly CaseDbContext _db;
    private readonly ISystemClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IWorkflowOrchestrator _workflows;
    private readonly IAgentDirectoryClient _agents;
    private readonly IClientConfigurationSource _configurations;
    private readonly IIntakeResolver _intakes;
    private readonly AssignmentOptions _assignment;
    private readonly ILogger<CaseService> _logger;

    public CaseService(
        CaseDbContext db,
        ISystemClock clock,
        ICurrentUser currentUser,
        IWorkflowOrchestrator workflows,
        IAgentDirectoryClient agents,
        IClientConfigurationSource configurations,
        IOptions<AssignmentOptions> assignment,
        ILogger<CaseService> logger,
        IIntakeResolver? intakes = null)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _workflows = workflows;
        _agents = agents;
        _configurations = configurations;
        _intakes = intakes ?? new UnavailableIntakeResolver();
        _assignment = assignment.Value;
        _logger = logger;
    }

    public async Task<Result<CaseResponse>> SubmitAsync(
        SubmitCaseRequest request,
        CancellationToken cancellationToken = default)
    {
        var errors = Validate(request);

        if (errors.Count > 0)
        {
            return Result<CaseResponse>.Fail(AppError.Validation(errors));
        }

        var now = _clock.UtcNow;

        var file = CaseFile.Submit(
            await NextReferenceNumberAsync(now, request.CustomerId?.Trim(), cancellationToken),
            request.ApplicantId.Trim(),
            request.ApplicantName.Trim(),
            request.ApplicantEmail.Trim(),
            request.SubjectName?.Trim(),
            now,
            request.CustomerId?.Trim(),
            request.ApplicantPhone?.Trim(),
            request.SubmittedByCorporateId,
            request.SubmittedByUserId,
            request.SubmittedByUserName);

        if (_assignment.AutoAssign)
        {
            // BRD: the owner is the agent with the lowest open caseload; Identity owns the roster.
            var agentId = await _agents.SelectAgentAsync(Roles.ValidationAgent, cancellationToken)
                          ?? _assignment.DefaultAgentId;

            if (!string.IsNullOrWhiteSpace(agentId))
            {
                var assigned = file.Assign(agentId!, now);

                if (assigned.IsFailure)
                {
                    return Result<CaseResponse>.Fail(assigned.Error!);
                }
            }
        }

        _db.Cases.Add(file);

        await CommitAsync(file, EventContext.System, cancellationToken);

        await TryStartWorkflowAsync(OptimaFyDefinitions.CaseLifecycle, file, cancellationToken);

        return Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    public async Task<Result<CaseResponse>> GetAsync(
        Guid caseId,
        CancellationToken cancellationToken = default)
    {
        var file = await _db.Cases
            .Include(item => item.Checks)
            .FirstOrDefaultAsync(item => item.Id == caseId, cancellationToken);

        return file is null
            ? Result<CaseResponse>.Fail(ErrorCodes.NotFound, $"Case {caseId} does not exist.")
            : Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    public async Task<Result<CaseResponse>> GetByReferenceAsync(
        string referenceNumber,
        CancellationToken cancellationToken = default)
    {
        var file = await _db.Cases
            .Include(item => item.Checks)
            .FirstOrDefaultAsync(item => item.ReferenceNumber == referenceNumber, cancellationToken);

        return file is null
            ? Result<CaseResponse>.Fail(ErrorCodes.NotFound,
                $"Case '{referenceNumber}' does not exist.")
            : Result<CaseResponse>.Ok(CaseResponse.From(file));
    }

    public async Task<PagedResult<CaseListItem>> ListAsync(
        CaseQuery query,
        CancellationToken cancellationToken = default)
    {
        var page = query.Page < 1 ? 1 : query.Page;
        var pageSize = query.PageSize is < 1 or > 200 ? 25 : query.PageSize;

        var cases = _db.Cases.AsNoTracking();

        if (query.Stage is { } stage)
        {
            cases = cases.Where(file => file.Stage == stage);
        }

        if (!string.IsNullOrWhiteSpace(query.OwnerAgentId))
        {
            cases = cases.Where(file => file.OwnerAgentId == query.OwnerAgentId);
        }

        if (!string.IsNullOrWhiteSpace(query.ApplicantId))
        {
            cases = cases.Where(file => file.ApplicantId == query.ApplicantId);
        }

        // Roadmap item 19, slice 5: a corporate's own view and the IMS corporate Applications tab.
        if (query.CorporateId is { } corporateId)
        {
            cases = cases.Where(file => file.SubmittedByCorporateId == corporateId);
        }

        // The key account manager's view: only the clients it owns. An empty set matches nothing, which
        // is the intended "see nothing" answer - never "see everything".
        if (query.ClientCodes is not null)
        {
            var codes = query.ClientCodes;

            cases = cases.Where(file => file.CustomerId != null && codes.Contains(file.CustomerId));
        }

        if (query.Open == true)
        {
            cases = cases.Where(file => file.Stage != CaseStage.Finalised
                && file.Stage != CaseStage.HandedToQa
                && file.Stage != CaseStage.Cancelled);
        }
        else if (query.Open == false)
        {
            cases = cases.Where(file => file.Stage == CaseStage.Finalised
                || file.Stage == CaseStage.HandedToQa
                || file.Stage == CaseStage.Cancelled);
        }

        var total = await cases.CountAsync(cancellationToken);

        var rows = await cases
            .OrderByDescending(file => file.LastTransitionAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(file => new
            {
                file.Id,
                file.ReferenceNumber,
                file.ApplicantName,
                file.Stage,
                file.Status,
                file.OwnerAgentId,
                file.SubmittedAt,
                file.LastTransitionAt,
                file.SubmittedByCorporateId,
                file.SubmittedByUserName,
            })
            .ToArrayAsync(cancellationToken);

        var items = rows
            .Select(row => new CaseListItem(
                row.Id,
                row.ReferenceNumber,
                row.ApplicantName,
                row.Stage,
                row.Status,
                CaseStatusCatalog.ToPortalStatus(row.Stage),
                row.OwnerAgentId,
                row.SubmittedAt,
                row.LastTransitionAt,
                row.SubmittedByCorporateId,
                row.SubmittedByUserName))
            .ToArray();

        return new PagedResult<CaseListItem>(items, page, pageSize, total);
    }
}

using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>
/// The onboarding ladder: draft -> submitted -> approved | rejected -> published, plus the resubmission
/// after a rejection.
/// <para>
/// Three rules shape this service. First, a decision always names the configuration version it was taken
/// on, and editing the record after a decision drops it back to <see cref="ClientOnboardingStatus.Draft"/>
/// (<see cref="Client.BumpConfiguration"/>) - so an approval can never describe a configuration nobody
/// reviewed. Second, publication is validated, not trusted: the review screen and the publish call ask the
/// same question. Third, publication writes an immutable snapshot, so an auditor compares the live record
/// against the bytes that were released instead of trusting a flag.
/// </para>
/// </summary>
public sealed partial class ClientOnboardingAdmin
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly ClientAuditLog _audit;

    public ClientOnboardingAdmin(
        OptimumCoreDbContext db,
        ISystemClock clock,
        ICurrentUser currentUser,
        ClientAuditLog audit)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
    }

    /// <summary>Hands the record to review. Also the resubmission after a rejection.</summary>
    public async Task<Result<ClientOnboardingResponse>> SubmitAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return NotFound(clientId);
        }

        if (!client.IsActive)
        {
            return Result<ClientOnboardingResponse>.Fail(ErrorCodes.ClientInactive,
                $"Client '{client.ClientCode}' is deactivated; reactivate it before submitting it for review.");
        }

        if (client.OnboardingStatus is not (ClientOnboardingStatus.Draft or ClientOnboardingStatus.Rejected))
        {
            return StateInvalid(client, "be submitted again");
        }

        var resubmission = client.OnboardingStatus == ClientOnboardingStatus.Rejected;
        var now = _clock.UtcNow;

        client.Submit(now);

        _db.ClientApprovals.Add(ClientApproval.Record(
            client.Id,
            resubmission ? ClientApprovalAction.Resubmitted : ClientApprovalAction.Submitted,
            client.ConfigurationVersion,
            _currentUser.SubjectName,
            now));

        _audit.Record(
            client.Id,
            resubmission ? ClientAuditActions.OnboardingResubmitted : ClientAuditActions.OnboardingSubmitted,
            ClientAuditEntityTypes.Onboarding,
            resubmission
                ? $"{client.ClientCode} resubmitted for review at configuration v{client.ConfigurationVersion}."
                : $"{client.ClientCode} submitted for review at configuration v{client.ConfigurationVersion}.",
            client.ConfigurationVersion);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientOnboardingResponse>.Ok(Project(client));
    }

    public async Task<Result<ClientOnboardingResponse>> ApproveAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return NotFound(clientId);
        }

        if (client.OnboardingStatus != ClientOnboardingStatus.Submitted)
        {
            return StateInvalid(client, "be approved");
        }

        var now = _clock.UtcNow;

        client.Approve(now);

        _db.ClientApprovals.Add(ClientApproval.Record(
            client.Id,
            ClientApprovalAction.Approved,
            client.ConfigurationVersion,
            _currentUser.SubjectName,
            now));

        _audit.Record(client.Id, ClientAuditActions.OnboardingApproved, ClientAuditEntityTypes.Onboarding,
            $"{client.ClientCode} approved at configuration v{client.ConfigurationVersion}.",
            client.ConfigurationVersion);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientOnboardingResponse>.Ok(Project(client));
    }

    /// <summary>A rejection is a reason and nothing else: it is the instruction the author works from.</summary>
    public async Task<Result<ClientOnboardingResponse>> RejectAsync(
        Guid clientId,
        RejectClientRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Reason))
        {
            return Result<ClientOnboardingResponse>.Fail(AppError.Validation(
                nameof(request.Reason), "A rejection reason is required."));
        }

        var client = await _db.Clients.FirstOrDefaultAsync(entity => entity.Id == clientId, cancellationToken);

        if (client is null)
        {
            return NotFound(clientId);
        }

        if (client.OnboardingStatus != ClientOnboardingStatus.Submitted)
        {
            return StateInvalid(client, "be rejected");
        }

        var now = _clock.UtcNow;
        var reason = request.Reason.Trim();

        client.Reject(reason, now);

        _db.ClientApprovals.Add(ClientApproval.Record(
            client.Id,
            ClientApprovalAction.Rejected,
            client.ConfigurationVersion,
            _currentUser.SubjectName,
            now,
            reason: reason));

        _audit.Record(client.Id, ClientAuditActions.OnboardingRejected, ClientAuditEntityTypes.Onboarding,
            $"{client.ClientCode} rejected at configuration v{client.ConfigurationVersion}: {reason}",
            client.ConfigurationVersion);

        await _db.SaveChangesAsync(cancellationToken);

        return Result<ClientOnboardingResponse>.Ok(Project(client));
    }

    internal static ClientOnboardingResponse Project(Client client) => new(
        client.Id,
        client.ClientCode,
        client.OnboardingStatus.ToString(),
        client.ConfigurationVersion,
        client.PublishedVersion,
        client.SubmittedAt,
        client.ApprovedAt,
        client.RejectedAt,
        client.RejectionReason,
        client.PublishedAt,
        client.HasUnpublishedChanges);

    private static Result<ClientOnboardingResponse> NotFound(Guid clientId) =>
        Result<ClientOnboardingResponse>.Fail(ErrorCodes.ClientNotFound, $"Client {clientId} does not exist.");

    private static Result<ClientOnboardingResponse> StateInvalid(Client client, string action) =>
        Result<ClientOnboardingResponse>.Fail(ErrorCodes.ClientOnboardingStateInvalid,
            $"Client '{client.ClientCode}' is '{client.OnboardingStatus}' and cannot {action} from that status.");
}

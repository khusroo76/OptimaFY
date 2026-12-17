using OptimaFY.Core.Common.Results;
using OptimaFY.OptimumCore.Application.Applicants;

namespace OptimaFY.OptimumCore.Application.Corporates;

/// <summary>
/// The signed-in corporate user's own notification history, the corporate portal's mirror of the applicant
/// portal's <c>/notifications</c> (roadmap item 19, slice 10). It reads the notification engine's recipient
/// history for the token's mailbox through the same gateway and maps the same delivery states, so a PRO sees
/// the one-time codes, password notices, invitations and upload receipts sent to their address.
/// </summary>
public sealed class CorporateInbox
{
    private readonly CorporateGate _gate;
    private readonly IApplicantNotificationGateway _notifications;

    public CorporateInbox(CorporateGate gate, IApplicantNotificationGateway notifications)
    {
        _gate = gate;
        _notifications = notifications;
    }

    public async Task<Result<IReadOnlyList<ApplicantNotificationResponse>>> ListAsync(
        Guid proId,
        CancellationToken cancellationToken = default)
    {
        var gate = await _gate.RequireActiveAsync(proId, cancellationToken: cancellationToken);

        if (gate.IsFailure)
        {
            return Result<IReadOnlyList<ApplicantNotificationResponse>>.Fail(gate.Error!);
        }

        var records = await _notifications.ListForRecipientAsync(gate.Value.User.Email, cancellationToken);

        return records.IsFailure
            ? Result<IReadOnlyList<ApplicantNotificationResponse>>.Fail(records.Error!)
            : Result<IReadOnlyList<ApplicantNotificationResponse>>.Ok(
                records.Value.Select(ApplicantNotificationResponse.From).ToArray());
    }
}

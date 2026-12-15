using System.Diagnostics;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>
/// Records a payment the applicant already completed on the frontend: the backend never calls a gateway.
/// B2B clients skip payment entirely. B2C payments are validated against the resolved quote and stored
/// once per reference; a duplicate active reference is a 409, while a rejected attempt may be retried.
/// </summary>
public sealed partial class ApplicantPayments
{
    private readonly OptimumCoreDbContext _db;
    private readonly ApplicantActivities _activities;
    private readonly ICurrentUser _currentUser;
    private readonly ISystemClock _clock;
    private readonly PaymentOptions _options;

    public ApplicantPayments(
        OptimumCoreDbContext db,
        ApplicantActivities activities,
        ICurrentUser currentUser,
        ISystemClock clock,
        IOptions<PaymentOptions> options)
    {
        _db = db;
        _activities = activities;
        _currentUser = currentUser;
        _clock = clock;
        _options = options.Value;
    }

    public async Task<Result<ApplicantPayment?>> PrepareAsync(
        Guid applicantId,
        Client client,
        string draftNumber,
        ApplicantPaymentDetailsRequest? details,
        ApplicantPaymentQuote quote,
        CancellationToken cancellationToken = default)
    {
        if (!string.Equals(client.PaymentType, PaymentTypes.B2C, StringComparison.OrdinalIgnoreCase))
        {
            return Result<ApplicantPayment?>.Ok(null);
        }

        if (details is null)
        {
            return Result<ApplicantPayment?>.Fail(
                AppError.Validation("payment", "Payment details are required for a B2C application."));
        }

        var now = _clock.UtcNow;
        var errors = ValidateDetails(details, quote, now);

        if (errors.Count > 0)
        {
            return Result<ApplicantPayment?>.Fail(AppError.Validation(errors));
        }

        return await RecordAsync(
            applicantId, client, draftNumber, details, quote, now, cancellationToken);
    }
}

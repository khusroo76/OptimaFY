using System.Globalization;
using OptimaFY.OptimumCore.Domain;

namespace OptimaFY.OptimumCore.Application.Applicants;

public sealed partial class ApplicantPayments
{
    private Dictionary<string, string[]> ValidateDetails(
        ApplicantPaymentDetailsRequest details,
        ApplicantPaymentQuote quote,
        DateTimeOffset now)
    {
        var errors = new Dictionary<string, string[]>();
        var reference = (details.PaymentReference ?? string.Empty).Trim();

        if (reference.Length == 0)
        {
            errors["paymentReference"] = ["A payment reference is required."];
        }
        else if (reference.Length > 120)
        {
            errors["paymentReference"] = ["A payment reference cannot be longer than 120 characters."];
        }

        if (details.PaidAt is null)
        {
            errors["paidAt"] = ["The payment time is required."];
        }
        else if (details.PaidAt.Value > now.AddMinutes(_options.AllowedFutureSkewMinutes))
        {
            errors["paidAt"] = ["The payment time cannot be in the future."];
        }
        else if (now - details.PaidAt.Value > TimeSpan.FromDays(_options.CaptureWindowDays))
        {
            errors["paidAt"] =
                [$"The payment is older than the {_options.CaptureWindowDays}-day capture window."];
        }

        if (details.Amount is null)
        {
            errors["amount"] = ["The paid amount is required."];
        }
        else if (details.Amount.Value <= 0)
        {
            errors["amount"] = ["The paid amount must be greater than zero."];
        }
        else if (details.Amount.Value != quote.Total)
        {
            errors["amount"] =
            [
                $"The paid amount {Money(details.Amount.Value)} does not match the quoted total " +
                $"{Money(quote.Total)} {quote.Currency}.",
            ];
        }

        if (!string.IsNullOrWhiteSpace(details.Currency)
            && !string.Equals(details.Currency.Trim(), quote.Currency, StringComparison.OrdinalIgnoreCase))
        {
            errors["currency"] = [$"The payment currency must be {quote.Currency}."];
        }

        if (!string.IsNullOrWhiteSpace(details.PackageCode)
            && !string.Equals(details.PackageCode.Trim(), quote.PackageCode, StringComparison.OrdinalIgnoreCase))
        {
            errors["packageCode"] = [$"The payment package must be {quote.PackageCode}."];
        }

        if (details.PackageCost is { } packageCost && packageCost != quote.PackageCost)
        {
            errors["packageCost"] =
                [$"The package cost {Money(packageCost)} does not match {Money(quote.PackageCost)}."];
        }

        if (details.CheckCount is { } checkCount && checkCount != quote.CheckCount)
        {
            errors["checkCount"] = [$"The check count must be {quote.CheckCount}."];
        }

        if (details.Total is { } total && details.Amount is { } amount && total != amount)
        {
            errors["total"] = ["The receipt total must equal the paid amount."];
        }

        if (details.AdditionalChecks is { Count: > 0 } items)
        {
            var expected = quote.OptionalCheckItems
                .OrderBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var supplied = items
                .OrderBy(item => item.Code, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var matches = expected.Length == supplied.Length
                          && expected.Zip(supplied).All(pair =>
                              string.Equals(pair.First.Code, pair.Second.Code, StringComparison.OrdinalIgnoreCase)
                              && pair.First.UnitCost == pair.Second.UnitCost);

            if (!matches)
            {
                errors["additionalChecks"] =
                    ["The additional checks must match the optional checks on the quote."];
            }
        }

        return errors;
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}

namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// Where a client package came from: a copy of a global catalogue package (the platform's standing offer)
/// or a package the client's own team authored. The distinction matters at revision time - a catalogue
/// copy is re-adopted, an authored package is re-versioned - and the UI shows it.
/// </summary>
public enum ClientPackageOrigin
{
    Catalog = 1,
    Authored = 2,
}

/// <summary>
/// One price of one client package, in one currency (decision 13). A package is offered in as many
/// currencies as the client sells in, and each price is stored as its own amount: no conversion happens
/// anywhere, because a converted price is a commercial decision, not an arithmetic result. The currency's
/// <see cref="Currency.DecimalPlaces"/> is what the amount is rendered at.
/// </summary>
public sealed class ClientPackagePrice
{
    public const int MaxAmountDecimals = 4;

    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid ClientPackageId { get; private set; }

    /// <summary>ISO 4217, upper case. Unique per package.</summary>
    public string CurrencyCode { get; private set; } = string.Empty;

    public decimal Amount { get; private set; }

    /// <summary>Mirrors the package flag; one currency may be quoted tax-inclusive and another net.</summary>
    public bool IsPriceInclusiveWithTax { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public string CreatedBy { get; private set; } = string.Empty;

    public byte[] RowVersion { get; set; } = [];

    public static ClientPackagePrice Set(
        Guid clientPackageId,
        string currencyCode,
        decimal amount,
        bool isPriceInclusiveWithTax,
        DateTimeOffset now,
        string createdBy) => new()
    {
        ClientPackageId = clientPackageId,
        CurrencyCode = Currency.Normalize(currencyCode),
        Amount = decimal.Round(amount, MaxAmountDecimals, MidpointRounding.AwayFromZero),
        IsPriceInclusiveWithTax = isPriceInclusiveWithTax,
        CreatedAt = now,
        CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "system" : createdBy,
    };

    public void Change(decimal amount, bool isPriceInclusiveWithTax, DateTimeOffset now)
    {
        Amount = decimal.Round(amount, MaxAmountDecimals, MidpointRounding.AwayFromZero);
        IsPriceInclusiveWithTax = isPriceInclusiveWithTax;
        UpdatedAt = now;
    }
}

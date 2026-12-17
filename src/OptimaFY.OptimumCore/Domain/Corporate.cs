namespace OptimaFY.OptimumCore.Domain;

/// <summary>Where a corporate stands in the review the IMS corporate screens drive.</summary>
public enum CorporateReviewStatus : byte
{
    Pending = 1,
    Active = 2,
    Suspended = 3,
    Rejected = 4,
}

/// <summary>How a corporate pays for a B2B submission; decided by Finance at review time.</summary>
public enum CorporatePaymentMethod : byte
{
    /// <summary>Prepaid wallet: each submission draws its price down from the balance.</summary>
    WalletTopUp = 1,

    /// <summary>Each submission is recorded against the corporate and invoiced at month end.</summary>
    MonthlyInvoice = 2,

    /// <summary>The submission is held until a payment reference is supplied.</summary>
    PayOnSubmit = 3,
}

/// <summary>The vocabulary the API accepts and returns for <see cref="CorporatePaymentMethod"/>.</summary>
public static class CorporatePaymentMethods
{
    public const string WalletTopUp = "wallet_top_up";
    public const string MonthlyInvoice = "monthly_invoice";
    public const string PayOnSubmit = "pay_on_submit";

    public static string ToCode(CorporatePaymentMethod method) => method switch
    {
        CorporatePaymentMethod.WalletTopUp => WalletTopUp,
        CorporatePaymentMethod.MonthlyInvoice => MonthlyInvoice,
        CorporatePaymentMethod.PayOnSubmit => PayOnSubmit,
        _ => throw new ArgumentOutOfRangeException(nameof(method)),
    };

    public static bool TryParse(string? value, out CorporatePaymentMethod method)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_'))
        {
            case WalletTopUp:
                method = CorporatePaymentMethod.WalletTopUp;
                return true;
            case MonthlyInvoice:
                method = CorporatePaymentMethod.MonthlyInvoice;
                return true;
            case PayOnSubmit:
                method = CorporatePaymentMethod.PayOnSubmit;
                return true;
            default:
                method = default;
                return false;
        }
    }
}

/// <summary>The review-status vocabulary, parsed the same way the payment method is.</summary>
public static class CorporateReviewStatuses
{
    public static bool TryParse(string? value, out CorporateReviewStatus status)
    {
        switch ((value ?? string.Empty).Trim().ToLowerInvariant())
        {
            case "pending":
                status = CorporateReviewStatus.Pending;
                return true;
            case "active":
                status = CorporateReviewStatus.Active;
                return true;
            case "suspended":
                status = CorporateReviewStatus.Suspended;
                return true;
            case "rejected":
                status = CorporateReviewStatus.Rejected;
                return true;
            default:
                status = default;
                return false;
        }
    }

    public static string ToCode(CorporateReviewStatus status) => status switch
    {
        CorporateReviewStatus.Pending => "pending",
        CorporateReviewStatus.Active => "active",
        CorporateReviewStatus.Suspended => "suspended",
        CorporateReviewStatus.Rejected => "rejected",
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };
}

/// <summary>A wallet movement: a top-up, a draw-down for a submission, a refund or an adjustment.</summary>
public enum CorporateWalletEntryType : byte
{
    TopUp = 1,
    Usage = 2,
    Refund = 3,
    Adjustment = 4,
}

public enum CorporateDemoRequestStatus : byte
{
    New = 1,
    Contacted = 2,
    Closed = 3,
}

/// <summary>
/// The PRO / business-partner organisation: a company that registers on the public portal against a client,
/// is reviewed by a key account manager and Finance, and - once Active - submits cases on behalf of applicants
/// (B2B). It is not a <see cref="Client"/>: the client is the platform's customer and owns the checks and the
/// workflow a corporate's submissions are pinned to, which is why <see cref="ClientId"/> is what binds the two
/// (roadmap item 18) and why a corporate cannot register against a client that does not accept business partners.
/// </summary>
public sealed class Corporate
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    /// <summary>The display code, <c>CORP-XXXXXXXX</c>; the sign-in identifier of its users is their email.</summary>
    public string CorporateCode { get; private set; } = string.Empty;

    public string CorporateName { get; private set; } = string.Empty;

    /// <summary>The business identifier the corporate supplied ("Corporate ID" on the profile): licence or CR number.</summary>
    public string? CorporateRegistrationId { get; private set; }

    public string? CorporateType { get; private set; }

    /// <summary>
    /// The client the corporate registered against (roadmap item 18). Null only on a corporate registered
    /// before the binding existed or seeded outside the portal; the IMS can attach one.
    /// </summary>
    public Guid? ClientId { get; private set; }

    /// <summary>The trading name, when it differs from the registered name.</summary>
    public string? TradeName { get; private set; }

    /// <summary>What the business does.</summary>
    public string? BusinessActivity { get; private set; }

    public string? Website { get; private set; }

    public string? CountryOfRegistration { get; private set; }

    public string? CountryOfOperation { get; private set; }

    public string? City { get; private set; }

    /// <summary>The sponsor named on the registration, when one was given.</summary>
    public string? Sponsor { get; private set; }

    /// <summary>A link to the corporate's logo. The solution keeps no blob store for it yet (roadmap item 3).</summary>
    public string? LogoUrl { get; private set; }

    /// <summary>The contact person's name ("Name" on the profile).</summary>
    public string ContactName { get; private set; } = string.Empty;

    /// <summary>Primary contact mailbox; the identifier of the primary owner's credential and of every invite.</summary>
    public string Email { get; private set; } = string.Empty;

    public string? PhoneNumber { get; private set; }

    public string? ContactType { get; private set; }

    public string? Address { get; private set; }

    /// <summary>Null until Finance decides it at review; a pending corporate has no payment method.</summary>
    public CorporatePaymentMethod? PaymentMethod { get; private set; }

    public CorporateReviewStatus ReviewStatus { get; private set; } = CorporateReviewStatus.Pending;

    /// <summary>The reviewer's remarks; the whole review is these remarks plus status and payment method.</summary>
    public string? Remarks { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public DateTimeOffset? ReviewedAt { get; private set; }

    /// <summary>
    /// The staff agent that last decided the review; null while the corporate is still Pending and on a
    /// corporate a client's auto-approval admitted without a reviewer.
    /// </summary>
    public Guid? ReviewedBy { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    /// <summary>True only when the corporate may trade: submissions and wallet draw-downs require it.</summary>
    public bool IsActive => ReviewStatus == CorporateReviewStatus.Active;

    public static Corporate Register(
        string corporateCode,
        Guid clientId,
        string corporateName,
        string? corporateRegistrationId,
        string? corporateType,
        string? sponsor,
        string? logoUrl,
        string contactName,
        string email,
        string? phoneNumber,
        string? contactType,
        string? address,
        DateTimeOffset now,
        string? tradeName = null,
        string? businessActivity = null,
        string? website = null,
        string? countryOfRegistration = null,
        string? countryOfOperation = null,
        string? city = null) => new()
    {
        CorporateCode = corporateCode,
        ClientId = clientId,
        CorporateName = corporateName.Trim(),
        CorporateRegistrationId = Blank(corporateRegistrationId),
        CorporateType = Blank(corporateType),
        TradeName = Blank(tradeName),
        BusinessActivity = Blank(businessActivity),
        Website = Blank(website),
        CountryOfRegistration = Blank(countryOfRegistration),
        CountryOfOperation = Blank(countryOfOperation),
        City = Blank(city),
        Sponsor = Blank(sponsor),
        LogoUrl = Blank(logoUrl),
        ContactName = contactName.Trim(),
        Email = NormaliseEmail(email),
        PhoneNumber = Blank(phoneNumber),
        ContactType = Blank(contactType),
        Address = Blank(address),
        ReviewStatus = CorporateReviewStatus.Pending,
        CreatedAt = now,
    };

    /// <summary>An omitted member keeps its value, so a partial edit never blanks a field by accident.</summary>
    public void UpdateProfile(
        DateTimeOffset now,
        string? corporateName = null,
        string? corporateRegistrationId = null,
        string? corporateType = null,
        string? sponsor = null,
        string? logoUrl = null,
        string? contactName = null,
        string? phoneNumber = null,
        string? contactType = null,
        string? address = null,
        string? tradeName = null,
        string? businessActivity = null,
        string? website = null,
        string? countryOfRegistration = null,
        string? countryOfOperation = null,
        string? city = null)
    {
        if (!string.IsNullOrWhiteSpace(corporateName))
        {
            CorporateName = corporateName.Trim();
        }

        CorporateRegistrationId = Blank(corporateRegistrationId) ?? CorporateRegistrationId;
        CorporateType = Blank(corporateType) ?? CorporateType;
        Sponsor = Blank(sponsor) ?? Sponsor;
        LogoUrl = Blank(logoUrl) ?? LogoUrl;
        ContactName = string.IsNullOrWhiteSpace(contactName) ? ContactName : contactName.Trim();
        PhoneNumber = Blank(phoneNumber) ?? PhoneNumber;
        ContactType = Blank(contactType) ?? ContactType;
        Address = Blank(address) ?? Address;
        TradeName = Blank(tradeName) ?? TradeName;
        BusinessActivity = Blank(businessActivity) ?? BusinessActivity;
        Website = Blank(website) ?? Website;
        CountryOfRegistration = Blank(countryOfRegistration) ?? CountryOfRegistration;
        CountryOfOperation = Blank(countryOfOperation) ?? CountryOfOperation;
        City = Blank(city) ?? City;
        UpdatedAt = now;
    }

    /// <summary>
    /// Binds the corporate to a client (roadmap item 18). Registration names the client; this is the IMS-only
    /// path that attaches one to a corporate registered before the binding existed, or corrects a wrong choice.
    /// </summary>
    public void AttachClient(Guid clientId, DateTimeOffset now)
    {
        ClientId = clientId;
        UpdatedAt = now;
    }

    /// <summary>
    /// Admits the corporate without a review because the client it registered against auto-approves business
    /// partners. Finance still decides the payment method, so it stays null until a review sets one.
    /// </summary>
    public void AutoApprove(string remark, DateTimeOffset now)
    {
        if (ReviewStatus != CorporateReviewStatus.Pending)
        {
            return;
        }

        ReviewStatus = CorporateReviewStatus.Active;
        Remarks = remark;
        ReviewedAt = now;
        ReviewedBy = null;
        UpdatedAt = now;
    }

    /// <summary>
    /// The review decision: status, payment method and remarks, saved together. A later review is a re-review
    /// (a suspension, a reinstatement, a change of payment method), which is why nothing here is one-way.
    /// </summary>
    public void Review(
        CorporateReviewStatus status,
        CorporatePaymentMethod? paymentMethod,
        string? remarks,
        Guid reviewedBy,
        DateTimeOffset at)
    {
        ReviewStatus = status;
        PaymentMethod = paymentMethod ?? PaymentMethod;
        Remarks = string.IsNullOrWhiteSpace(remarks) ? Remarks : remarks.Trim();
        ReviewedBy = reviewedBy;
        ReviewedAt = at;
        UpdatedAt = at;
    }

    public static string NormaliseEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>A display code: <c>CORP-</c> plus eight hex characters, unique by the index on the column.</summary>
    public static string GenerateCode() => $"CORP-{Guid.NewGuid():N}"[..13].ToUpperInvariant();

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// One movement on a corporate's wallet. The ledger is append-only; the balance, the topped-up total and the
/// used total are sums of these rows, so a balance can always be explained from its entries.
/// </summary>
public sealed class CorporateWalletEntry
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public Guid CorporateId { get; private set; }

    public CorporateWalletEntryType EntryType { get; private set; }

    /// <summary>
    /// Signed: a top-up, a refund and a positive adjustment add, a usage draw-down and a negative adjustment
    /// subtract. The balance is the sum of this column.
    /// </summary>
    public decimal SignedAmount { get; private set; }

    public string Currency { get; private set; } = string.Empty;

    /// <summary>The payment reference Finance recorded for a top-up, or the application reference for a usage.</summary>
    public string? Reference { get; private set; }

    public string? Note { get; private set; }

    public DateTimeOffset OccurredAt { get; private set; }

    /// <summary>The staff agent that recorded the movement; null for a movement the portal made for itself.</summary>
    public Guid? RecordedBy { get; private set; }

    public byte[] RowVersion { get; set; } = [];

    public static CorporateWalletEntry TopUp(
        Guid corporateId,
        decimal amount,
        string currency,
        string? reference,
        string? note,
        Guid? recordedBy,
        DateTimeOffset now) => new()
    {
        CorporateId = corporateId,
        EntryType = CorporateWalletEntryType.TopUp,
        SignedAmount = Math.Abs(amount),
        Currency = NormaliseCurrency(currency),
        Reference = Blank(reference),
        Note = Blank(note),
        OccurredAt = now,
        RecordedBy = recordedBy,
    };

    /// <summary>A draw-down for one B2B submission; the amount is stored as a negative movement.</summary>
    public static CorporateWalletEntry Usage(
        Guid corporateId,
        decimal amount,
        string currency,
        string reference,
        Guid? recordedBy,
        DateTimeOffset now) => new()
    {
        CorporateId = corporateId,
        EntryType = CorporateWalletEntryType.Usage,
        SignedAmount = -Math.Abs(amount),
        Currency = NormaliseCurrency(currency),
        Reference = Blank(reference),
        OccurredAt = now,
        RecordedBy = recordedBy,
    };

    public static string NormaliseCurrency(string? currency) =>
        (currency ?? string.Empty).Trim().ToUpperInvariant();

    private static string? Blank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>
/// A "Request for demo" submitted from the public portal and worked from the IMS corporate list. It carries
/// no account: the person may never register, which is why it is its own row rather than a Pending corporate.
/// </summary>
public sealed class CorporateDemoRequest
{
    public Guid Id { get; private set; } = Guid.NewGuid();

    public string FullName { get; private set; } = string.Empty;

    public string Email { get; private set; } = string.Empty;

    public string? PhoneNumber { get; private set; }

    public string? CorporateName { get; private set; }

    public string? Message { get; private set; }

    public CorporateDemoRequestStatus Status { get; private set; } = CorporateDemoRequestStatus.New;

    public DateTimeOffset CreatedAt { get; private set; }

    public DateTimeOffset? UpdatedAt { get; private set; }

    public Guid? HandledBy { get; private set; }

    public string? Notes { get; private set; }

    public static CorporateDemoRequest Submit(
        string fullName,
        string email,
        string? phoneNumber,
        string? corporateName,
        string? message,
        DateTimeOffset now) => new()
    {
        FullName = fullName.Trim(),
        Email = Corporate.NormaliseEmail(email),
        PhoneNumber = string.IsNullOrWhiteSpace(phoneNumber) ? null : phoneNumber.Trim(),
        CorporateName = string.IsNullOrWhiteSpace(corporateName) ? null : corporateName.Trim(),
        Message = string.IsNullOrWhiteSpace(message) ? null : message.Trim(),
        Status = CorporateDemoRequestStatus.New,
        CreatedAt = now,
    };

    public void UpdateStatus(CorporateDemoRequestStatus status, string? notes, Guid handledBy, DateTimeOffset at)
    {
        Status = status;
        Notes = string.IsNullOrWhiteSpace(notes) ? Notes : notes.Trim();
        HandledBy = handledBy;
        UpdatedAt = at;
    }
}

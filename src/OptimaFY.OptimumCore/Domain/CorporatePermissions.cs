namespace OptimaFY.OptimumCore.Domain;

/// <summary>
/// What a corporate user may do inside the business-partner portal (roadmap item 19, slice 4). The flags
/// combine freely - "any combination of roles" - and the primary owner holds all of them implicitly, so a
/// corporate can never lock itself out of its own account.
/// </summary>
[Flags]
public enum CorporatePermission
{
    None = 0,

    /// <summary>Submit a B2B case under the corporate's payment method.</summary>
    CreateCase = 1,

    /// <summary>Read the wallet, the charges and the invoices.</summary>
    ViewBilling = 2,

    /// <summary>See every case the corporate's users submitted, not only the caller's own.</summary>
    ViewAllCases = 4,

    /// <summary>Invite, edit, deactivate and remove the corporate's users.</summary>
    ManageUsers = 8,

    All = CreateCase | ViewBilling | ViewAllCases | ManageUsers,
}

/// <summary>
/// The wire vocabulary of <see cref="CorporatePermission"/>: one code per flag, the order the screens print
/// them in, and the one place a request's <c>permissions</c> array is parsed.
/// </summary>
public static class CorporatePermissions
{
    public const string CreateCase = "create_case";
    public const string ViewBilling = "view_billing";
    public const string ViewAllCases = "view_all_cases";
    public const string ManageUsers = "manage_users";

    public static readonly IReadOnlyList<string> AllCodes =
        [CreateCase, ViewBilling, ViewAllCases, ManageUsers];

    /// <summary>The codes for a flag set, in the canonical order; empty for <see cref="CorporatePermission.None"/>.</summary>
    public static string[] ToCodes(CorporatePermission permissions)
    {
        var codes = new List<string>(4);

        if (permissions.HasFlag(CorporatePermission.CreateCase))
        {
            codes.Add(CreateCase);
        }

        if (permissions.HasFlag(CorporatePermission.ViewBilling))
        {
            codes.Add(ViewBilling);
        }

        if (permissions.HasFlag(CorporatePermission.ViewAllCases))
        {
            codes.Add(ViewAllCases);
        }

        if (permissions.HasFlag(CorporatePermission.ManageUsers))
        {
            codes.Add(ManageUsers);
        }

        return [.. codes];
    }

    /// <summary>
    /// Parses a request's permission list. An unknown code is reported through
    /// <paramref name="unknown"/> rather than silently dropped, so a typo cannot quietly grant nothing.
    /// </summary>
    public static bool TryParse(IEnumerable<string?>? codes, out CorporatePermission permissions, out string? unknown)
    {
        permissions = CorporatePermission.None;
        unknown = null;

        foreach (var raw in codes ?? [])
        {
            switch ((raw ?? string.Empty).Trim().ToLowerInvariant())
            {
                case CreateCase:
                    permissions |= CorporatePermission.CreateCase;
                    break;
                case ViewBilling:
                    permissions |= CorporatePermission.ViewBilling;
                    break;
                case ViewAllCases:
                    permissions |= CorporatePermission.ViewAllCases;
                    break;
                case ManageUsers:
                    permissions |= CorporatePermission.ManageUsers;
                    break;
                case "":
                    break;
                default:
                    unknown ??= raw;
                    break;
            }
        }

        return unknown is null;
    }

    public const string ValidationMessage =
        "Permissions must be create_case, view_billing, view_all_cases or manage_users.";

    /// <summary>Reads the permission claims off a validated principal.</summary>
    public static CorporatePermission FromClaims(IEnumerable<string> codes) =>
        TryParse(codes, out var permissions, out _) ? permissions : CorporatePermission.None;

    public static bool Has(IEnumerable<string> codes, CorporatePermission permission) =>
        permission == CorporatePermission.None || FromClaims(codes).HasFlag(permission);
}

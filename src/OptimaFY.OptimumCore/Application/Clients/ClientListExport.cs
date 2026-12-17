using System.Globalization;
using System.Text;

namespace OptimaFY.OptimumCore.Application.Clients;

/// <summary>
/// The List Corporate-style CSV export of the client list (roadmap item 18): the filtered, sorted rows of
/// <see cref="ClientDirectory.ExportAsync"/> as RFC 4180 text - a header row, then one line per client, with a
/// cell quoted and its quotes doubled when it carries a comma, a quote or a line break.
/// </summary>
public static class ClientListExport
{
    /// <summary>The header row, in the order the cells are written.</summary>
    public static readonly string[] Columns =
    [
        "clientCode",
        "clientNameEn",
        "clientNameAr",
        "aliasName",
        "urlName",
        "status",
        "countryCode",
        "paymentType",
        "serviceProvider",
        "serviceType",
        "paymentGateway",
        "smsGateway",
        "authenticationMethod",
        "enableBusinessPartners",
        "autoApproveBusinessPartners",
        "enableReferenceBasedRegistration",
        "enableFeedback",
        "kamName",
        "createdAt",
        "updatedAt",
    ];

    public static string ToCsv(IReadOnlyList<ClientResponse> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine(string.Join(',', Columns));

        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(',', Cells(row).Select(Escape)));
        }

        return builder.ToString();
    }

    private static IEnumerable<string?> Cells(ClientResponse row) =>
    [
        row.ClientCode,
        row.ClientNameEn,
        row.ClientNameAr,
        row.AliasName,
        row.UrlName,
        row.Status,
        row.CountryCode,
        row.PaymentType,
        row.ServiceProvider,
        row.ServiceType,
        row.PaymentGateway,
        row.SmsGateway,
        row.AuthenticationMethod,
        row.EnableBusinessPartners ? "true" : "false",
        row.AutoApproveBusinessPartners ? "true" : "false",
        row.EnableReferenceBasedRegistration ? "true" : "false",
        row.EnableFeedback ? "true" : "false",
        row.KamName,
        row.CreatedAt.ToString("u", CultureInfo.InvariantCulture),
        row.UpdatedAt?.ToString("u", CultureInfo.InvariantCulture),
    ];

    /// <summary>A cell is quoted when it needs it; quotes inside are doubled.</summary>
    public static string Escape(string? value)
    {
        var text = value ?? string.Empty;

        return text.Contains(',') || text.Contains('"') || text.Contains('\n') || text.Contains('\r')
            ? $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : text;
    }
}

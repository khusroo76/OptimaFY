using System.Globalization;
using System.Net;
using System.Text;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>Renders the Letter of Authorisation as a printable HTML page (and the basis of the signed PDF).</summary>
public static class LoaHtmlBuilder
{
    public static string Build(
        string draftNumber,
        string applicantName,
        string clientName,
        string packageCode,
        IReadOnlyList<string> checks,
        decimal quoteTotal,
        string currency,
        string? signerName,
        DateTimeOffset? signedAt)
    {
        static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        var html = new StringBuilder();

        html.AppendLine("<!DOCTYPE html>");
        html.AppendLine("<html lang=\"en\"><head><meta charset=\"utf-8\"/>");
        html.AppendLine($"<title>Letter of Authorisation - {E(draftNumber)}</title>");
        html.AppendLine("<style>body{font-family:Arial,Helvetica,sans-serif;margin:40px;color:#111}h1{font-size:20px}table{border-collapse:collapse;margin-top:16px}td,th{border:1px solid #999;padding:6px 10px;text-align:left}.signature{margin-top:32px}</style>");
        html.AppendLine("</head><body>");
        html.AppendLine("<h1>LETTER OF AUTHORISATION</h1>");
        html.AppendLine($"<p><strong>Application:</strong> {E(draftNumber)}</p>");
        html.AppendLine($"<p><strong>Applicant:</strong> {E(applicantName)}</p>");
        html.AppendLine($"<p><strong>Client:</strong> {E(clientName)}</p>");
        html.AppendLine($"<p><strong>Package:</strong> {E(packageCode)}</p>");
        html.AppendLine("<table><thead><tr><th>Check</th></tr></thead><tbody>");

        foreach (var check in checks)
        {
            html.AppendLine($"<tr><td>{E(check)}</td></tr>");
        }

        html.AppendLine("</tbody></table>");
        html.AppendLine(
            $"<p><strong>Quoted total:</strong> {quoteTotal.ToString("0.00", CultureInfo.InvariantCulture)} {E(currency)}</p>");
        html.AppendLine(
            "<p>I confirm that the information and documents submitted with this application are true and complete to the best of my knowledge. I authorise OptimaFY and its client to verify the information provided and to run the checks listed above.</p>");
        html.AppendLine("<div class=\"signature\">");

        if (signedAt is { } when)
        {
            html.AppendLine($"<p><strong>Signed by:</strong> {E(signerName)}</p>");
            html.AppendLine(
                $"<p><strong>Signed at (UTC):</strong> {when.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}</p>");
        }
        else
        {
            html.AppendLine("<p><em>Not signed yet.</em></p>");
        }

        html.AppendLine("</div></body></html>");

        return html.ToString();
    }
}

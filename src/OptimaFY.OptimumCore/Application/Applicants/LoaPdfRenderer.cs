using System.Globalization;
using System.Text;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>Everything the signed Letter of Authorisation PDF prints.</summary>
public sealed record LoaPdfModel(
    string DraftNumber,
    string ApplicantName,
    string ClientName,
    string PackageCode,
    IReadOnlyList<string> Checks,
    decimal QuoteTotal,
    string Currency,
    string SignerName,
    DateTimeOffset SignedAt,
    byte[]? SignatureImageJpeg = null);

/// <summary>Seam for rendering the signed LOA; tests can replace the shipped dependency-free writer.</summary>
public interface ILoaPdfRenderer
{
    byte[] Render(LoaPdfModel model);
}

/// <summary>
/// A minimal, dependency-free PDF 1.4 writer: one A4 page, Helvetica text, and an optional JPEG signature
/// image embedded with DCTDecode. It writes a correct xref table and stream lengths, which is what
/// readers actually verify; no library and no native binary is involved.
/// </summary>
public sealed class SimpleLoaPdfRenderer : ILoaPdfRenderer
{
    public byte[] Render(LoaPdfModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var content = new StringBuilder();
        var hasImage = model.SignatureImageJpeg is { Length: > 0 } jpeg
                       && LoaPdfDocument.TryReadJpegSize(jpeg, out _, out _);

        var bottomLimit = hasImage ? 175 : 60;
        var y = 790;

        foreach (var line in BuildLines(model))
        {
            foreach (var wrapped in Wrap(line, 88))
            {
                if (y < bottomLimit)
                {
                    break;
                }

                WriteText(content, wrapped, 56, y, wrapped == "LETTER OF AUTHORISATION" ? 16 : 11);
                y -= 16;
            }
        }

        if (hasImage)
        {
            var jpegBytes = model.SignatureImageJpeg!;
            LoaPdfDocument.TryReadJpegSize(jpegBytes, out var width, out var height);

            // Fit the signature inside a 190 x 70 box above the footer.
            var scale = Math.Min(190.0 / width, 70.0 / height);
            var drawWidth = (int)Math.Max(1, width * scale);
            var drawHeight = (int)Math.Max(1, height * scale);

            content.AppendLine(
                string.Create(CultureInfo.InvariantCulture,
                    $"q {drawWidth} 0 0 {drawHeight} 56 90 cm /Im1 Do Q"));
        }

        content.AppendLine("BT /F1 9 Tf 56 44 Td (Signed electronically in the OptimaFY applicant portal.) Tj ET");

        return LoaPdfDocument.Assemble(content.ToString(), hasImage ? model.SignatureImageJpeg : null);
    }

    private static IEnumerable<string> BuildLines(LoaPdfModel model)
    {
        yield return "LETTER OF AUTHORISATION";
        yield return string.Empty;
        yield return $"Application: {model.DraftNumber}";
        yield return $"Applicant: {model.ApplicantName}";
        yield return $"Client: {model.ClientName}";
        yield return $"Package: {model.PackageCode}";
        yield return $"Checks: {string.Join(", ", model.Checks)}";
        yield return $"Quoted total: {model.QuoteTotal.ToString("0.00", CultureInfo.InvariantCulture)} {model.Currency}";
        yield return string.Empty;
        yield return "I confirm that the information and documents submitted with this application are true and";
        yield return "complete to the best of my knowledge. I authorise OptimaFY and its client to verify the";
        yield return "information provided and to run the checks listed above.";
        yield return string.Empty;
        yield return $"Signed by: {model.SignerName}";
        yield return $"Signed at (UTC): {model.SignedAt.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}";
    }

    private static void WriteText(StringBuilder content, string text, int x, int y, int fontSize)
    {
        var escaped = text.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

        content.AppendLine(
            string.Create(CultureInfo.InvariantCulture,
                $"BT /F1 {fontSize} Tf {x} {y} Td ({escaped}) Tj ET"));
    }

    private static IEnumerable<string> Wrap(string line, int width)
    {
        if (line.Length <= width)
        {
            yield return line;
            yield break;
        }

        var current = new StringBuilder();

        foreach (var word in line.Split(' '))
        {
            if (current.Length > 0 && current.Length + 1 + word.Length > width)
            {
                yield return current.ToString();
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(word);
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }
}

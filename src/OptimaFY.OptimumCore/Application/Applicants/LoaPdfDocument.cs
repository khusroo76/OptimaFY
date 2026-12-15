using System.Globalization;
using System.Text;

namespace OptimaFY.OptimumCore.Application.Applicants;

/// <summary>Builds the bytes of the single-page LOA PDF: objects, streams, xref table and trailer.</summary>
internal static class LoaPdfDocument
{
    public static byte[] Assemble(string content, byte[]? jpeg)
    {
        var contentBytes = Encoding.Latin1.GetBytes(content);
        var objects = new List<byte[]>();

        void Add(string ascii) => objects.Add(Encoding.Latin1.GetBytes(ascii));

        Add("<< /Type /Catalog /Pages 2 0 R >>");
        Add("<< /Type /Pages /Kids [3 0 R] /Count 1 >>");

        var hasImage = jpeg is { Length: > 0 };

        Add(hasImage
            ? "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> /XObject << /Im1 5 0 R >> >> /Contents 6 0 R >>"
            : "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 4 0 R >> >> /Contents 5 0 R >>");

        Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");

        if (hasImage)
        {
            TryReadJpegSize(jpeg!, out var width, out var height);

            var header = Encoding.Latin1.GetBytes(
                $"<< /Type /XObject /Subtype /Image /Width {width} /Height {height} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length {jpeg!.Length} >>\nstream\n");

            var footer = Encoding.Latin1.GetBytes("\nendstream");

            var imageObject = new byte[header.Length + jpeg.Length + footer.Length];
            header.CopyTo(imageObject, 0);
            jpeg.CopyTo(imageObject, header.Length);
            footer.CopyTo(imageObject, header.Length + jpeg.Length);

            objects.Add(imageObject);
        }

        var streamHeader = Encoding.Latin1.GetBytes($"<< /Length {contentBytes.Length} >>\nstream\n");
        var streamFooter = Encoding.Latin1.GetBytes("\nendstream");
        var contentObject = new byte[streamHeader.Length + contentBytes.Length + streamFooter.Length];
        streamHeader.CopyTo(contentObject, 0);
        contentBytes.CopyTo(contentObject, streamHeader.Length);
        streamFooter.CopyTo(contentObject, streamHeader.Length + contentBytes.Length);

        objects.Add(contentObject);

        using var output = new MemoryStream();
        output.Write(Encoding.Latin1.GetBytes("%PDF-1.4\n%âãÏÓ\n"));

        var offsets = new List<long>();

        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(output.Position);
            output.Write(Encoding.Latin1.GetBytes($"{index + 1} 0 obj\n"));
            output.Write(objects[index]);
            output.Write(Encoding.Latin1.GetBytes("\nendobj\n"));
        }

        var xrefOffset = output.Position;

        var xref = new StringBuilder();
        xref.Append(objects.Count + 1).Append('\n');
        xref.Append("0000000000 65535 f \n");

        foreach (var offset in offsets)
        {
            xref.Append(offset.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
        }

        output.Write(Encoding.Latin1.GetBytes(
            $"xref\n{xref}trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n"));

        return output.ToArray();
    }

    /// <summary>Reads width and height from the first SOFn marker of a baseline/progressive JPEG.</summary>
    public static bool TryReadJpegSize(byte[] jpeg, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8)
        {
            return false;
        }

        var index = 2;

        while (index + 9 < jpeg.Length)
        {
            if (jpeg[index] != 0xFF)
            {
                index++;
                continue;
            }

            var marker = jpeg[index + 1];

            if (marker is 0xD8 or 0xD9 || (marker >= 0xD0 && marker <= 0xD7))
            {
                index += 2;
                continue;
            }

            if (marker is 0xC0 or 0xC1 or 0xC2 or 0xC3 or 0xC5 or 0xC6 or 0xC7
                or 0xC9 or 0xCA or 0xCB or 0xCD or 0xCE or 0xCF)
            {
                height = (jpeg[index + 5] << 8) | jpeg[index + 6];
                width = (jpeg[index + 7] << 8) | jpeg[index + 8];

                return width > 0 && height > 0;
            }

            var segmentLength = (jpeg[index + 2] << 8) | jpeg[index + 3];

            if (segmentLength < 2)
            {
                return false;
            }

            index += 2 + segmentLength;
        }

        return false;
    }
}

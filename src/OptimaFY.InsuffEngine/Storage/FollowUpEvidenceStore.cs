using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Common.Errors;
using OptimaFY.Core.Common.Results;
using OptimaFY.InsuffEngine.Application;

namespace OptimaFY.InsuffEngine.Storage;

/// <summary>Metadata of a file that was validated and written to the evidence root.</summary>
public sealed record StoredEvidenceFile(string FileName, string ContentType, long SizeBytes, string StoragePath);

/// <summary>
/// Keeps the proof behind a follow-up (a call screenshot, a WhatsApp thread, the resubmitted form).
/// The database stores the metadata, the bytes live on the filesystem so a 10 MB photo never lands in a
/// row; swapping this for object storage is a registration change only.
/// </summary>
public interface IFollowUpEvidenceStore
{
    /// <summary>Checks the declared type and size before a single byte is written.</summary>
    Result<StoredEvidenceFile> Validate(string? fileName, string? contentType, long sizeBytes);

    Task<Result<StoredEvidenceFile>> SaveAsync(
        Guid insufficiencyId,
        string fileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken = default);

    Stream? OpenRead(string storagePath);
}

/// <summary>Filesystem implementation with the BRD §9.3 guard rails (types, 10 MB each).</summary>
public sealed class FollowUpEvidenceStore : IFollowUpEvidenceStore
{
    private readonly string _root;
    private readonly InsufficiencyOptions _options;

    public FollowUpEvidenceStore(
        IHostEnvironment environment,
        IOptions<InsufficiencyOptions> options)
    {
        _options = options.Value;

        var configured = string.IsNullOrWhiteSpace(_options.EvidencePath)
            ? "evidence/insufficiencies"
            : _options.EvidencePath;

        _root = Path.IsPathRooted(configured)
            ? configured
            : Path.Combine(environment.ContentRootPath, configured);
    }

    public Result<StoredEvidenceFile> Validate(string? fileName, string? contentType, long sizeBytes)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return Result<StoredEvidenceFile>.Fail(
                ErrorCodes.ValidationFailed, "An evidence file needs a name.");
        }

        var type = (contentType ?? string.Empty).Trim().ToLowerInvariant();

        if (!_options.AllowedEvidenceTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
        {
            return Result<StoredEvidenceFile>.Fail(ErrorCodes.DocumentTypeNotAllowed,
                $"'{type}' is not an accepted evidence type; use {string.Join(", ", _options.AllowedEvidenceTypes)}.");
        }

        if (sizeBytes <= 0)
        {
            return Result<StoredEvidenceFile>.Fail(
                ErrorCodes.ValidationFailed, "The evidence file is empty.");
        }

        return sizeBytes > _options.MaxEvidenceBytes
            ? Result<StoredEvidenceFile>.Fail(ErrorCodes.DocumentTooLarge,
                $"Evidence is limited to {_options.MaxEvidenceBytes / (1024 * 1024)} MB per file.")
            : Result<StoredEvidenceFile>.Ok(new StoredEvidenceFile(fileName, type, sizeBytes, string.Empty));
    }

    public async Task<Result<StoredEvidenceFile>> SaveAsync(
        Guid insufficiencyId,
        string fileName,
        string contentType,
        Stream content,
        CancellationToken cancellationToken = default)
    {
        var safeName = Path.GetFileName(fileName);
        var folder = Path.Combine(_root, insufficiencyId.ToString("N"));
        var storedName = $"{Guid.NewGuid():N}{Path.GetExtension(safeName)}";
        var absolute = Path.Combine(folder, storedName);

        Directory.CreateDirectory(folder);

        await using (var target = File.Create(absolute))
        {
            await content.CopyToAsync(target, cancellationToken);
        }

        var size = new FileInfo(absolute).Length;
        var validation = Validate(safeName, contentType, size);

        if (validation.IsFailure)
        {
            File.Delete(absolute);
            return validation;
        }

        var relative = Path.Combine(insufficiencyId.ToString("N"), storedName).Replace('\\', '/');

        return Result<StoredEvidenceFile>.Ok(
            new StoredEvidenceFile(safeName, validation.Value.ContentType, size, relative));
    }

    public Stream? OpenRead(string storagePath)
    {
        var absolute = Path.Combine(_root, storagePath.Replace('/', Path.DirectorySeparatorChar));

        // Never serve a path outside the evidence root, whatever the row says.
        var full = Path.GetFullPath(absolute);

        return !full.StartsWith(Path.GetFullPath(_root), StringComparison.Ordinal) || !File.Exists(full)
            ? null
            : File.OpenRead(full);
    }
}

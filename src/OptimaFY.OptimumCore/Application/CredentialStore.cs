using Microsoft.EntityFrameworkCore;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

/// <summary>
/// The write path for <see cref="CoreCredential"/> rows: one place that hashes, normalises the
/// identifier and upserts, so registration, an administrator reset and the bootstrap cannot drift
/// apart. Nothing here calls <c>SaveChangesAsync</c>; the caller owns the transaction and its audit row.
/// </summary>
public sealed class CredentialStore
{
    private readonly OptimumCoreDbContext _db;
    private readonly ISystemClock _clock;

    public CredentialStore(OptimumCoreDbContext db, ISystemClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public Task<CoreCredential?> FindAsync(
        UserType userType,
        string identifier,
        CancellationToken cancellationToken = default)
    {
        var normalised = CoreCredential.Normalise(identifier);

        return _db.Credentials.FirstOrDefaultAsync(
            credential => credential.UserType == userType && credential.Identifier == normalised,
            cancellationToken);
    }

    public Task<CoreCredential?> FindForSubjectAsync(
        UserType userType,
        Guid subjectId,
        CancellationToken cancellationToken = default) =>
        _db.Credentials.FirstOrDefaultAsync(
            credential => credential.UserType == userType && credential.SubjectId == subjectId,
            cancellationToken);

    /// <summary>
    /// Creates the credential when the principal has none, otherwise replaces the password (which also
    /// clears the failure counter and any lock). The identifier is refreshed either way, so renaming an
    /// employee code does not leave a credential nobody can find.
    /// </summary>
    public async Task<CoreCredential> SetPasswordAsync(
        UserType userType,
        Guid subjectId,
        string identifier,
        string password,
        CancellationToken cancellationToken = default)
    {
        var credential = await FindForSubjectAsync(userType, subjectId, cancellationToken);
        var now = _clock.UtcNow;

        if (credential is null)
        {
            credential = CoreCredential.Create(
                userType, subjectId, identifier, PasswordHasher.Hash(password), now);

            _db.Credentials.Add(credential);

            return credential;
        }

        credential.Rename(identifier);
        credential.SetPassword(PasswordHasher.Hash(password), now);

        return credential;
    }

    /// <summary>
    /// Creates the credential of an invited principal: a hash nobody knows, so the account can be listed
    /// and audited from the start but no password opens it until <c>first-login</c> replaces the hash. An
    /// existing credential is returned untouched, so re-registering cannot reset a password.
    /// </summary>
    public async Task<CoreCredential> InviteAsync(
        UserType userType,
        Guid subjectId,
        string identifier,
        CancellationToken cancellationToken = default)
    {
        var credential = await FindForSubjectAsync(userType, subjectId, cancellationToken);

        if (credential is not null)
        {
            return credential;
        }

        credential = CoreCredential.CreateInvitation(
            userType,
            subjectId,
            identifier,
            PasswordHasher.Hash(Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N")),
            _clock.UtcNow);

        _db.Credentials.Add(credential);

        return credential;
    }

    /// <summary>Keeps an existing credential pointing at the current identifier; no-op when there is none.</summary>
    public async Task RenameAsync(
        UserType userType,
        Guid subjectId,
        string identifier,
        CancellationToken cancellationToken = default)
    {
        var credential = await FindForSubjectAsync(userType, subjectId, cancellationToken);

        credential?.Rename(identifier);
    }
}

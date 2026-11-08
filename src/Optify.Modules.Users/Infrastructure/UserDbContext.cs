using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Optify.Modules.Users.Domain;

namespace Optify.Modules.Users.Infrastructure;

/// <summary>
/// EF Core context that owns Identity tables (AspNetUsers, AspNetRoles, etc.)
/// and configures indexes for custom fields.
/// </summary>
public class UserDbContext : IdentityDbContext<ApplicationUser, ApplicationRole, string>
{
    /// <summary>
    /// Initializes a new instance of the <see cref="UserDbContext"/> class.
    /// </summary>
    /// <param name="options">The options to be used by the DbContext.</param>
    public UserDbContext(DbContextOptions<UserDbContext> options) : base(options) { }

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder mb)
    {
        base.OnModelCreating(mb);

        mb.Entity<ApplicationUser>(e =>
        {
            e.HasIndex(x => x.ClientId);
            e.HasIndex(x => x.IsActive);
            e.HasIndex(x => x.UserType);
        });
    }
}
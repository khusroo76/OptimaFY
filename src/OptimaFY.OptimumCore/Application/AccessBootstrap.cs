using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.OptimumCore.Domain;
using OptimaFY.OptimumCore.Persistence;

namespace OptimaFY.OptimumCore.Application;

public sealed class AccessBootstrapOptions
{
    public const string SectionName = "OptimumCore:Bootstrap";

    public bool Enabled { get; set; } = true;

    public string EmployeeCode { get; set; } = "EMP-1001";

    public string Email { get; set; } = "admin@optimafy.local";

    public string FullName { get; set; } = "OptimaFY Administrator";

    public string Branch { get; set; } = "HQ";

    /// <summary>Code of the level-1 organisation unit; created once, before the first administrator.</summary>
    public string RootCode { get; set; } = "HQ";

    public string RootName { get; set; } = "OptimaFY";

    /// <summary>
    /// Password given to the seeded administrator so the first sign-in works without an out-of-band
    /// reset. Empty means "no credential": the bootstrap then creates an account nobody can sign in
    /// with until an administrator sets a password. Development only — override it per environment.
    /// </summary>
    public string SeedPassword { get; set; } = string.Empty;
}

/// <summary>
/// Seeds the first administrator when the roster is empty. Registration requires the administrator
/// role, so without this bootstrap nobody could ever be registered. Disable the section once real
/// staff exist: the seeded employee code can mint an administrator token.
/// </summary>
public sealed class AccessBootstrap : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly AccessBootstrapOptions _options;
    private readonly ISystemClock _clock;
    private readonly ILogger<AccessBootstrap> _logger;

    public AccessBootstrap(
        IServiceScopeFactory scopeFactory,
        IOptions<AccessBootstrapOptions> options,
        ISystemClock clock,
        ILogger<AccessBootstrap> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _clock = clock;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled || string.IsNullOrWhiteSpace(_options.EmployeeCode))
        {
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<OptimumCoreDbContext>();
            var orgUnits = scope.ServiceProvider.GetRequiredService<OrgUnitService>();
            var credentials = scope.ServiceProvider.GetRequiredService<CredentialStore>();

            var root = await orgUnits.EnsureRootAsync(_options.RootCode, _options.RootName, cancellationToken);

            if (root.IsFailure)
            {
                _logger.LogWarning("Bootstrap root unit skipped: {Reason}", root.Error!.Message);

                return;
            }

            var admin = await db.Agents
                .FirstOrDefaultAsync(agent => agent.EmployeeCode == _options.EmployeeCode, cancellationToken);

            if (admin is null)
            {
                if (await db.Agents.AnyAsync(cancellationToken))
                {
                    return;
                }

                admin = Agent.Register(
                    _options.EmployeeCode,
                    _options.Email,
                    _options.FullName,
                    _options.Branch,
                    [Roles.Admin],
                    _clock.UtcNow);

                admin.SetOrgUnit(root.Value.Id);

                db.Agents.Add(admin);
                db.UserRoles.Add(UserRole.Grant(admin.Id, Roles.Admin));

                _logger.LogWarning(
                    "Bootstrap administrator '{EmployeeCode}' created; disable {Section}:Enabled once real staff are registered",
                    _options.EmployeeCode,
                    AccessBootstrapOptions.SectionName);
            }

            await EnsureSeedPasswordAsync(credentials, admin, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Access bootstrap skipped: the roster could not be inspected");
        }
    }

    /// <summary>
    /// Adds the seeded password only when the administrator has no credential yet, so a database
    /// created before password sign-in (or a password an operator has since changed) is never reset
    /// on restart.
    /// </summary>
    private async Task EnsureSeedPasswordAsync(
        CredentialStore credentials,
        Agent admin,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.SeedPassword))
        {
            return;
        }

        var existing = await credentials.FindForSubjectAsync(UserType.Internal, admin.Id, cancellationToken);

        if (existing is not null)
        {
            return;
        }

        await credentials.SetPasswordAsync(
            UserType.Internal, admin.Id, admin.EmployeeCode, _options.SeedPassword, cancellationToken);

        _logger.LogWarning(
            "Sign-in password seeded for '{EmployeeCode}' from {Section}:SeedPassword; change it after the first sign-in",
            admin.EmployeeCode,
            AccessBootstrapOptions.SectionName);
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

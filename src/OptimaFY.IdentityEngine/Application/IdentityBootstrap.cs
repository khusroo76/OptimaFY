using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;
using OptimaFY.IdentityEngine.Domain;
using OptimaFY.IdentityEngine.Persistence;

namespace OptimaFY.IdentityEngine.Application;

public sealed class IdentityBootstrapOptions
{
    public const string SectionName = "Identity:Bootstrap";

    public bool Enabled { get; set; } = true;

    public string EmployeeCode { get; set; } = "EMP-1001";

    public string Email { get; set; } = "admin@optimafy.local";

    public string FullName { get; set; } = "OptimaFY Administrator";

    public string Branch { get; set; } = "HQ";
}

/// <summary>
/// Seeds the first administrator when the roster is empty. Registration requires the administrator
/// role, so without this bootstrap nobody could ever be registered. Disable the section once real
/// staff exist: the seeded employee code can mint an administrator token.
/// </summary>
public sealed class IdentityBootstrap : IHostedService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IdentityBootstrapOptions _options;
    private readonly ISystemClock _clock;
    private readonly ILogger<IdentityBootstrap> _logger;

    public IdentityBootstrap(
        IServiceScopeFactory scopeFactory,
        IOptions<IdentityBootstrapOptions> options,
        ISystemClock clock,
        ILogger<IdentityBootstrap> logger)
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
            var db = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();

            if (await db.Agents.AnyAsync(cancellationToken))
            {
                return;
            }

            db.Agents.Add(Agent.Register(
                _options.EmployeeCode,
                _options.Email,
                _options.FullName,
                _options.Branch,
                [Roles.Admin],
                _clock.UtcNow));

            await db.SaveChangesAsync(cancellationToken);

            _logger.LogWarning(
                "Bootstrap administrator '{EmployeeCode}' created; disable Identity:Bootstrap:Enabled once real staff are registered",
                _options.EmployeeCode);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Identity bootstrap skipped: the roster could not be inspected");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

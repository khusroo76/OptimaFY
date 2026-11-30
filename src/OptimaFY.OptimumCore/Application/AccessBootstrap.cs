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
                "Bootstrap administrator '{EmployeeCode}' created; disable {Section}:Enabled once real staff are registered",
                _options.EmployeeCode,
                AccessBootstrapOptions.SectionName);
        }
        catch (Exception exception)
        {
            _logger.LogWarning(exception, "Access bootstrap skipped: the roster could not be inspected");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

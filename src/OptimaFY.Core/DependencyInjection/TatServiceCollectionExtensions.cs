using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OptimaFY.Core.Domain.Sla;

namespace OptimaFY.Core.DependencyInjection;

public static class TatServiceCollectionExtensions
{
    /// <summary>
    /// Registers the TAT agreement read every clock makes. Both the case clocks and the insufficiency clock
    /// resolve the same document from the same place, which is what stops the two of them from colouring the
    /// same insufficiency differently.
    /// </summary>
    public static IServiceCollection AddOptimaFyTatAgreements(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<TatAgreementOptions>()
            .Bind(configuration.GetSection(TatAgreementOptions.SectionName));

        services.AddHttpClient<ITatAgreementSource, TatAgreementClient>(client =>
            client.Timeout = TimeSpan.FromSeconds(5));

        return services;
    }
}

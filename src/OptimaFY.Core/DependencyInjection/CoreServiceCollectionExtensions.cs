using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OptimaFY.Core.Messaging;
using OptimaFY.Core.Persistence;
using OptimaFY.Core.Security;
using OptimaFY.Core.Time;

namespace OptimaFY.Core.DependencyInjection;

public static class CoreServiceCollectionExtensions
{
    /// <summary>
    /// Registers the cross-cutting services every OptimaFY service needs: clock, working
    /// calendar, event bus, outbox dispatcher, authentication and the current-user accessor.
    /// </summary>
    public static IServiceCollection AddOptimaFyCore(
        this IServiceCollection services,
        IConfiguration configuration,
        bool addAuthentication = true)
    {
        services.AddSingleton<ISystemClock, SystemClock>();

        var workingDayOptions = configuration.GetSection(WorkingDayOptions.SectionName).Get<WorkingDayOptions>()
                                ?? new WorkingDayOptions();
        services.AddSingleton(workingDayOptions);
        services.AddSingleton<IWorkingDayCalendar>(_ => new WorkingDayCalendar(workingDayOptions));

        services.AddOptions<KafkaOptions>().Bind(configuration.GetSection(KafkaOptions.SectionName));
        services.AddOptions<MessagingOptions>().Bind(configuration.GetSection(MessagingOptions.SectionName));
        services.AddOptions<OutboxOptions>().Bind(configuration.GetSection(OutboxOptions.SectionName));

        if (UseInMemoryBus(configuration))
        {
            services.AddSingleton<IEventBus, InMemoryEventBus>();
            services.AddHostedService<InMemoryBusNotice>();
        }
        else
        {
            services.AddSingleton<IEventBus, KafkaEventBus>();
        }

        // The outbox dispatcher is registered per service by AddOptimaFyDatabase<TContext>.

        if (addAuthentication)
        {
            services.AddOptimaFyAuthentication(configuration);
        }
        else
        {
            services.TryAddCurrentUser();
        }

        return services;
    }

    /// <summary>Resolves the configured working calendar without a container (used by design-time and tests).</summary>
    public static WorkingDayOptions ReadWorkingDayOptions(this IConfiguration configuration) =>
        configuration.GetSection(WorkingDayOptions.SectionName).Get<WorkingDayOptions>() ?? new WorkingDayOptions();

    public static bool UseInMemoryBus(this IConfiguration configuration)
    {
        var messaging = configuration.GetSection(MessagingOptions.SectionName).Get<MessagingOptions>();
        var kafka = configuration.GetSection(KafkaOptions.SectionName).Get<KafkaOptions>();

        return messaging?.UseInMemory == true || kafka?.Enabled == false;
    }

    /// <summary>
    /// Registers a Kafka consumer that runs in Kafka mode only. In in-memory mode the caller keeps
    /// using the in-process bus, so no broker is required for tests or offline demos.
    /// </summary>
    public static IServiceCollection AddOptimaFyConsumer<TConsumer>(this IServiceCollection services, IConfiguration configuration)
        where TConsumer : class, IHostedService
    {
        if (!configuration.UseInMemoryBus())
        {
            services.AddHostedService<TConsumer>();
        }

        return services;
    }
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OptimaFY.Core.DependencyInjection;
using OptimaFY.Core.Messaging;
using Xunit;

namespace OptimaFY.Tests.Messaging;

/// <summary>
/// Choosing the bus is a configuration decision, but it has an operational consequence worth pinning:
/// the in-process bus cannot reach another service, so the host warns about it at startup.
/// </summary>
public sealed class MessageBusRegistrationTests
{
    private static IConfiguration Configuration(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Select(pair =>
                new KeyValuePair<string, string?>(pair.Key, pair.Value)))
            .Build();

    private static ServiceCollection Services(IConfiguration configuration)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptimaFyCore(configuration, addAuthentication: false);
        return services;
    }

    [Fact]
    public void Disabled_kafka_selects_the_in_process_bus_and_warns_at_startup()
    {
        var services = Services(Configuration(
            ("Kafka:Enabled", "false"),
            ("Messaging:UseInMemory", "true")));

        Assert.Equal(
            typeof(InMemoryEventBus),
            services.Single(descriptor => descriptor.ServiceType == typeof(IEventBus)).ImplementationType);

        Assert.Contains(services, descriptor =>
            descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType == typeof(InMemoryBusNotice));
    }

    [Fact]
    public void Enabled_kafka_selects_the_broker_bus_without_the_notice()
    {
        var services = Services(Configuration(
            ("Kafka:Enabled", "true"),
            ("Messaging:UseInMemory", "false")));

        Assert.Equal(
            typeof(KafkaEventBus),
            services.Single(descriptor => descriptor.ServiceType == typeof(IEventBus)).ImplementationType);

        Assert.DoesNotContain(services, descriptor =>
            descriptor.ServiceType == typeof(IHostedService)
            && descriptor.ImplementationType == typeof(InMemoryBusNotice));
    }
}

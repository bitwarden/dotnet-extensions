using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;

namespace Bitwarden.Server.Sdk.MessageBroker.Topology.Tests;

internal static class AmqpTestBroker
{
    // Self-hosted ships RabbitMQ 4.3.6 and Lite ships LavinMQ, which MESSAGING_TESTS_AMQP_IMAGE can name instead.
    public static string Image =>
        System.Environment.GetEnvironmentVariable("MESSAGING_TESTS_AMQP_IMAGE") is { Length: > 0 } image ? image : "rabbitmq:4.3.6";

    public static IWaitForContainerOS Ready =>
        Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete|Finished startup");
}

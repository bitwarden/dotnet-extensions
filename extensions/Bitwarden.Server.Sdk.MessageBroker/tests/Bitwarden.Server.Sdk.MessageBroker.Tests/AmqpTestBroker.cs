using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

internal static class AmqpTestBroker
{
    public static string Image => "rabbitmq@sha256:aa82e78ca0dfa59f4eeb9e8086ac7b5c8e0b31a7bb978d948c6d32756802fb27"; // 4.4.1

    public static IWaitForContainerOS StartupComplete =>
        Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete");
}

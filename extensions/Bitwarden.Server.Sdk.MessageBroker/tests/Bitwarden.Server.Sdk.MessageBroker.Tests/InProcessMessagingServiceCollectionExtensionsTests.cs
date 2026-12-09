using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class InProcessMessagingServiceCollectionExtensionsTests
{
    // Each broker setting on its own is refused beside in-process messaging: a message would go to one or the other.
    [Theory]
    [InlineData(nameof(MessagingOptions.RabbitUri), "amqp://broker:5672/")]
    [InlineData(nameof(MessagingOptions.AzureServiceBusConnectionString), "Endpoint=sb://broker.servicebus.windows.net/")]
    [InlineData(nameof(MessagingOptions.AzureServiceBusFullyQualifiedNamespace), "broker.servicebus.windows.net")]
    public void AddInProcessMessaging_WithABrokerConfigured_IsRefused(string setting, string value)
    {
        var options = Options(setting, value);

        var refused = Assert.Throws<OptionsValidationException>(() => options.Value);

        Assert.Equal(
            "The service sends its messages in process, and a broker is configured as well. Remove the broker's settings "
            + "(RabbitUri, AzureServiceBusConnectionString, AzureServiceBusFullyQualifiedNamespace).",
            Assert.Single(refused.Failures));
    }

    [Fact]
    public void AddInProcessMessaging_WithNoBrokerConfigured_Validates()
    {
        Assert.NotNull(Options(setting: null, value: null).Value);
    }

    private static IOptions<MessagingOptions> Options(string? setting, string? value)
    {
        var services = new ServiceCollection();
        services.AddOptions<MessagingOptions>().Configure(options =>
        {
            switch (setting)
            {
                case nameof(MessagingOptions.RabbitUri):
                    options.RabbitUri = value;
                    break;
                case nameof(MessagingOptions.AzureServiceBusConnectionString):
                    options.AzureServiceBusConnectionString = value;
                    break;
                case nameof(MessagingOptions.AzureServiceBusFullyQualifiedNamespace):
                    options.AzureServiceBusFullyQualifiedNamespace = value;
                    break;
            }
        });
        services.AddInProcessMessaging(new InProcessMessaging());
        return services.BuildServiceProvider().GetRequiredService<IOptions<MessagingOptions>>();
    }
}

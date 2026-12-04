using Azure.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class AzureServiceBusConfigurationTests
{
    private const string Namespace = "bitwarden-test.servicebus.windows.net";

    private static ServiceProvider BuildProvider(Dictionary<string, string?> settings, Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddMetrics();
        services.AddLogging();
        services.AddPublisher<MyItemPayload, MyItem>("test");
        services.AddOptions<MessagingOptions>().BindConfiguration("");
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    [Fact]
    public async Task ANamespaceSelectsAzureServiceBusWithTheRegisteredCredential()
    {
        var credential = new RecordingCredential();
        await using var provider = BuildProvider(
            new() { ["AzureServiceBusFullyQualifiedNamespace"] = Namespace },
            services => services.AddKeyedSingleton<TokenCredential>(MessageBrokerKeys.Credential, credential));

        var connection = provider.GetRequiredService<AzureServiceBusConnection>();
        var publisher = provider.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(MessageBrokerKeys.Publisher<MyItemPayload>("test"));

        Assert.Equal(Namespace, connection.Client.FullyQualifiedNamespace);
        Assert.Same(credential, connection.Credential);
        Assert.StartsWith("AzureServiceBusPublisher", publisher.GetType().Name);
    }

    [Fact]
    public async Task ANamespaceWithNoRegisteredCredentialIsRefused()
    {
        await using var provider = BuildProvider(new() { ["AzureServiceBusFullyQualifiedNamespace"] = Namespace });

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<MessagingOptions>>().Value);
        Assert.Equal([MessagingCredentialValidator.Missing], refused.Failures);
    }

    [Fact]
    public void AConnectionToANamespaceWithNoCredentialIsRefused()
    {
        var options = Options.Create(new MessagingOptions { AzureServiceBusFullyQualifiedNamespace = Namespace });

        var refused = Assert.Throws<InvalidOperationException>(() => new AzureServiceBusConnection(options));
        Assert.Equal(
            "AzureServiceBusFullyQualifiedNamespace is set, but no credential is registered for it. " +
            "Register the broker's TokenCredential under MessageBrokerKeys.Credential, for example a ManagedIdentityCredential " +
            "for the service's managed identity.",
            refused.Message);
    }

    [Fact]
    public async Task AnUnkeyedCredentialRegisteredForSomethingElseIsNotTaken()
    {
        var credential = new RecordingCredential();
        await using var provider = BuildProvider(
            new() { ["AzureServiceBusFullyQualifiedNamespace"] = Namespace },
            services => services.AddSingleton<TokenCredential>(credential));

        var refused = Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<MessagingOptions>>().Value);
        Assert.Equal([MessagingCredentialValidator.Missing], refused.Failures);
    }

    [Fact]
    public async Task AConnectionStringStillSelectsAzureServiceBus()
    {
        await using var provider = BuildProvider(new()
        {
            ["AzureServiceBusConnectionString"] = $"Endpoint=sb://{Namespace}/;SharedAccessKeyName=test;SharedAccessKey=dGVzdA==",
        });

        var connection = provider.GetRequiredService<AzureServiceBusConnection>();

        Assert.Equal(Namespace, connection.Client.FullyQualifiedNamespace);
        Assert.Null(connection.Credential);
    }

    [Fact]
    public void AConnectionStringAndANamespaceTogetherAreRefused()
    {
        var result = new MessagingOptionsValidator().Validate(null, new MessagingOptions
        {
            AzureServiceBusConnectionString = $"Endpoint=sb://{Namespace}/;SharedAccessKeyName=test;SharedAccessKey=dGVzdA==",
            AzureServiceBusFullyQualifiedNamespace = Namespace,
        });

        Assert.Equal(
            ["Both AzureServiceBusConnectionString and AzureServiceBusFullyQualifiedNamespace are configured; set the connection string for a shared access key or the namespace for a token credential, not both."],
            result.Failures);
    }

    [Fact]
    public void ANamespaceAndRabbitTogetherAreRefused()
    {
        var result = new MessagingOptionsValidator().Validate(null, new MessagingOptions
        {
            AzureServiceBusFullyQualifiedNamespace = Namespace,
            RabbitUri = "amqp://localhost/",
        });

        Assert.Equal(
            ["Both Azure Service Bus and RabbitUri are configured; only one messaging backend can be active at a time."],
            result.Failures);
    }

    private sealed class RecordingCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            ValueTask.FromResult(GetToken(requestContext, cancellationToken));
    }
}

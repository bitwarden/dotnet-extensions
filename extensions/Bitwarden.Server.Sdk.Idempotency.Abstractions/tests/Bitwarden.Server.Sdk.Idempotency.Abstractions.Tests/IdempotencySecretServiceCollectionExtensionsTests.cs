using Bitwarden.Server.Sdk.CryptoPrimitives;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Bitwarden.Server.Sdk.Idempotency.Abstractions.Tests;

public sealed class IdempotencySecretServiceCollectionExtensionsTests
{
    private static readonly CacheSecret Secret = new(Enumerable.Repeat((byte)1, CacheSecret.Length).ToArray());

    [Fact]
    public void AddIdempotencySecret_ReadsTheConfiguredSecret()
    {
        var secret = Resolve(new ServiceCollection().AddIdempotencySecret(), IdempotencySecretTests.Configuration(IdempotencySecretTests.Base64(Secret)), "Production");

        Assert.Equal(Secret, secret.Value);
    }

    [Fact]
    public void AddIdempotencySecret_NamesTheServiceAsTheHostDoes()
    {
        var secret = Resolve(new ServiceCollection().AddIdempotencySecret(), IdempotencySecretTests.Configuration(null), "Development");

        Assert.Equal("test", secret.ServiceName);
    }

    [Fact]
    public void AddIdempotencySecret_UnsetInDevelopment_IsTheDevelopmentSecret()
    {
        var secret = Resolve(new ServiceCollection().AddIdempotencySecret(), IdempotencySecretTests.Configuration(null), "Development");

        Assert.Equal(CacheSecret.Development, secret.Value);
    }

    // A container built without a host has no environment, so is treated as not Development and has no service name;
    // one without configuration has no secret.
    [Fact]
    public void AddIdempotencySecret_WithNoEnvironmentOrConfiguration_RequiresASecret()
    {
        var services = new ServiceCollection().AddIdempotencySecret();

        const string unset = "Idempotency:Secret must be set outside Development.";
        Assert.Equal(unset, Assert.Throws<InvalidOperationException>(() => Resolve(services, IdempotencySecretTests.Configuration(null), null)).Message);
        Assert.Equal(unset, Assert.Throws<InvalidOperationException>(() => Resolve(services, null, "Production")).Message);
        Assert.Equal(CacheSecret.Development, Resolve(services, null, "Development").Value);
    }

    // Registered before, a secret is kept: a test or a host may supply its own.
    [Fact]
    public void AddIdempotencySecret_KeepsASecretAlreadyRegistered()
    {
        var services = new ServiceCollection();
        services.AddSingleton(new IdempotencySecret(Secret, "test-service"));
        services.AddIdempotencySecret();

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IdempotencySecret));
        Assert.Equal(Secret, Assert.IsType<IdempotencySecret>(descriptor.ImplementationInstance).Value);
    }

    // The host reads the secret as it starts its hosted services, so a service deployed without one fails to start.
    [Fact]
    public void AddIdempotencySecret_ChecksTheSecretAsTheHostStarts()
    {
        var services = new ServiceCollection().AddIdempotencySecret();
        var check = Assert.Single(services, d => d.ServiceType == typeof(IHostedService));

        var refusal = Assert.Throws<InvalidOperationException>(() =>
            check.ImplementationFactory!(new Provider(IdempotencySecretTests.Configuration(null), "Production", services)));
        Assert.Equal("Idempotency:Secret must be set outside Development.", refusal.Message);
        Assert.IsAssignableFrom<IHostedService>(
            check.ImplementationFactory!(new Provider(IdempotencySecretTests.Configuration(IdempotencySecretTests.Base64(Secret)), "Production", services)));
    }

    [Fact]
    public void AddIdempotencySecret_Twice_ChecksOnce()
    {
        var services = new ServiceCollection().AddIdempotencySecret().AddIdempotencySecret();

        Assert.Single(services, d => d.ServiceType == typeof(IHostedService));
    }

    private static IdempotencySecret Resolve(IServiceCollection services, IConfiguration? configuration, string? environment)
    {
        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IdempotencySecret));
        Assert.Equal(ServiceLifetime.Singleton, descriptor.Lifetime);

        return (IdempotencySecret)descriptor.ImplementationFactory!(new Provider(configuration, environment));
    }

    // Resolves the configuration and environment given, and IdempotencySecret from its registration in services.
    private sealed class Provider(IConfiguration? configuration, string? environment, IServiceCollection? services = null)
        : IServiceProvider
    {
        public object? GetService(Type serviceType) =>
            serviceType == typeof(IConfiguration) ? configuration
            : serviceType == typeof(IHostEnvironment) && environment is not null ? new Environment(environment)
            : serviceType == typeof(IdempotencySecret) && services is not null
                ? services.Single(d => d.ServiceType == typeof(IdempotencySecret)).ImplementationFactory!(this)
            : null;
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "test";

        public string ContentRootPath { get; set; } = string.Empty;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}

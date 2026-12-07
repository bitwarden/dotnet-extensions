using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace Bitwarden.Server.Sdk.RateLimiting.Tests;

/// <summary>
/// A Redis of its own for the shared per-address counts.
/// </summary>
public sealed class RateLimitRedisFixture : IAsyncLifetime
{
    private const int InnerRedisPort = 6379;

    public IContainer Container { get; } = new ContainerBuilder()
        .WithImage("redis@sha256:87c61606a75b9881ae72965b6c1e3a6d676294877cad108035812c34b06b7434") // 8.12.1-alpine
        .WithPortBinding(InnerRedisPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
        .Build();

    public string ConnectionString => $"{Container.Hostname}:{Container.GetMappedPublicPort(InnerRedisPort)}";

    public async ValueTask InitializeAsync() => await Container.StartAsync(TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync() => await Container.DisposeAsync();
}

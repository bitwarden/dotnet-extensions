using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using StackExchange.Redis;

namespace Bitwarden.Server.Sdk.Idempotency.Tests;

/// <summary>
/// A Redis of its own for the idempotency keys, and one connection to it that the tests read through, opened once and
/// closed before the container: under the whole suite's load, reads through a connection opened per read and never
/// closed failed inside the Redis client.
/// </summary>
public sealed class IdempotencyRedisFixture : IAsyncLifetime
{
    private const int InnerRedisPort = 6379;

    private readonly IContainer _redis = new ContainerBuilder()
        .WithImage("redis@sha256:87c61606a75b9881ae72965b6c1e3a6d676294877cad108035812c34b06b7434") // 8.12.1-alpine
        .WithPortBinding(InnerRedisPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Ready to accept connections"))
        .Build();

    private ConnectionMultiplexer? _connection;

    public string ConnectionString => $"{_redis.Hostname}:{_redis.GetMappedPublicPort(InnerRedisPort)}";

    public IDatabase Database => (_connection ?? throw new InvalidOperationException("The test Redis isn't started.")).GetDatabase();

    public async ValueTask InitializeAsync()
    {
        await _redis.StartAsync(TestContext.Current.CancellationToken);
        _connection = await ConnectionMultiplexer.ConnectAsync(ConnectionString);
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        await _redis.DisposeAsync();
    }
}

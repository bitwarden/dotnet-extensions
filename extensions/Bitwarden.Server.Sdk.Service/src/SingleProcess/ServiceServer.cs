using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// The web server a service has in a single process: starting it hands the service's pipeline to the host, whose one
/// server listens on every service's addresses.
/// </summary>
internal sealed class ServiceServer : IServer
{
    private readonly ServerAddressesFeature _addresses = new();

    public ServiceServer(IEnumerable<string> addresses)
    {
        foreach (var address in addresses)
        {
            _addresses.Addresses.Add(address);
        }

        Features.Set<IServerAddressesFeature>(_addresses);
    }

    public IFeatureCollection Features { get; } = new FeatureCollection();

    /// <summary>
    /// The service's pipeline, once its host has started it; null before.
    /// </summary>
    public IServiceApplication? Application { get; private set; }

    public Task StartAsync<TContext>(IHttpApplication<TContext> application, CancellationToken cancellationToken)
        where TContext : notnull
    {
        Application = new ServiceApplication<TContext>(application);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        Application = null;
        return Task.CompletedTask;
    }

    public void Dispose()
    {
    }
}

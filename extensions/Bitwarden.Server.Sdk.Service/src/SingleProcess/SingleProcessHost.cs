using System.Runtime.InteropServices;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// Runs several services in one process, each in its own DI container, behind one web server.
/// </summary>
/// <remarks>
/// <para>
/// Each service is built by <see cref="Service.Build"/>, exactly as it is on its own: its own container, hosting layer,
/// request scopes, logging and background work. The host adds only what one process changes: each service's own
/// settings, what the services share (through the <c>compose</c> callback, for example in-process messaging), and one
/// web server listening on every service's addresses, which passes each request to the service listening on its port.
/// </para>
/// <para>
/// Every service is built before any starts, so whatever a service declares to the others (its subscriptions, its
/// command queues) exists before any of them sends. The web server starts before the services, so a service that calls
/// another as it starts reaches it: each service is served once it has started, and until then the web server answers
/// its requests with 503. A service that fails to start stops every service already started; a service that stops on
/// its own stops them all.
/// </para>
/// </remarks>
public sealed class SingleProcessHost : IAsyncDisposable
{
    private readonly IReadOnlyList<WebApplication> _services;
    private readonly WebApplication _listener;
    private readonly RequestDispatcher _dispatcher;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _serverStarted;

    private SingleProcessHost(IReadOnlyList<WebApplication> services, WebApplication listener, RequestDispatcher dispatcher)
    {
        _services = services;
        _listener = listener;
        _dispatcher = dispatcher;
        foreach (var service in services)
        {
            service.Lifetime.ApplicationStopping.Register(() => _stopped.TrySetResult());
        }
    }

    /// <summary>
    /// Builds every service, and the web server they share, without starting them.
    /// </summary>
    /// <param name="args">The process's arguments, for the web server's own settings.</param>
    /// <param name="services">The services, each with its own settings.</param>
    /// <param name="compose">
    /// Runs on each service's registrations after every one of its own, with that service's configuration: where the
    /// host shares something among its services.
    /// </param>
    /// <returns>The host, not yet started.</returns>
    /// <exception cref="ArgumentException">Two services have the same name, or none is given.</exception>
    /// <exception cref="InvalidOperationException">
    /// A service listens on no address, on something that isn't an address, on port 0, on a port another service listens
    /// on, or on HTTPS with no certificate of its own.
    /// </exception>
    public static SingleProcessHost Build(
        string[] args, IEnumerable<SingleProcessService> services, Action<IServiceCollection, IConfiguration>? compose = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(services);

        var entries = services.ToList();
        if (entries.Count == 0)
        {
            throw new ArgumentException("A single-process host needs at least one service.", nameof(services));
        }

        var duplicate = entries.GroupBy(entry => entry.Service.ServiceIdentifier).FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
        {
            throw new ArgumentException($"The service '{duplicate.Key}' is given more than once.", nameof(services));
        }

        var built = new List<WebApplication>();
        try
        {
            var servers = new Dictionary<int, ServiceServer>();
            var listeners = new Listeners();
            foreach (var entry in entries)
            {
                entry.Service.Composition = new SingleProcessComposition(
                    entry.Settings,
                    (registrations, configuration) =>
                    {
                        compose?.Invoke(registrations, configuration);
                        registrations.Replace(ServiceDescriptor.Singleton<IServer>(
                            new ServiceServer(InternalTlsServer.ConfiguredAddresses(configuration))));
                        registrations.Replace(ServiceDescriptor.Singleton<IHostLifetime, ServiceLifetime>());
                    });

                var app = entry.Service.Build();
                built.Add(app);
                var server = (ServiceServer)app.Services.GetRequiredService<IServer>();
                var own = OwnConfiguration(entry.Service.OwnSources);
                try
                {
                    listeners.Add(entry.Service.ServiceIdentifier, app.Configuration, own, server, servers);
                }
                finally
                {
                    (own as IDisposable)?.Dispose();
                }
            }

            var listenerBuilder = WebApplication.CreateSlimBuilder(args);

            // The slim builder leaves out reading HTTPS endpoints and their certificates from configuration, which a
            // service's own builder has.
            listenerBuilder.WebHost.UseKestrelHttpsConfiguration();
            listenerBuilder.Configuration.AddInMemoryCollection(listeners.Settings);
            listenerBuilder.WebHost.ConfigureKestrel(kestrel =>
            {
                foreach (var (endpoint, certificate) in listeners.Certificates)
                {
                    kestrel.ConfigurationLoader!.Endpoint(endpoint, options => options.HttpsOptions.ServerCertificate = certificate);
                }
            });

            return new SingleProcessHost(built, listenerBuilder.Build(), new RequestDispatcher(servers));
        }
        catch
        {
            foreach (var app in built)
            {
                ((IDisposable)app).Dispose();
            }

            throw;
        }
    }

    /// <summary>
    /// Starts the web server, then every service. Each service is served once it has started; until then the web
    /// server answers its requests with 503.
    /// </summary>
    /// <param name="cancellationToken">Abandons starting.</param>
    /// <returns>A task that completes when every service is serving.</returns>
    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        var server = _listener.Services.GetRequiredService<IServer>();
        try
        {
            // First, since a service may call another in the process as it starts, as a service checks its credential
            // with the identity service. A port already in use or an unreadable certificate fails here, before any
            // service has started.
            await server.StartAsync(_dispatcher, cancellationToken);
            _serverStarted = true;
            await Task.WhenAll(_services.Select(service => service.StartAsync(cancellationToken)));
        }
        catch
        {
            if (_serverStarted)
            {
                // Within the shutdown timeout, as StopAsync: a request still open on a service already started would
                // otherwise keep the host from ever failing.
                using var timeout = ShutdownTimeout();
                await server.StopAsync(timeout.Token);
                _serverStarted = false;
            }

            await StopServicesAsync(CancellationToken.None);
            throw;
        }
    }

    /// <summary>
    /// Stops the web server, then every service. Requests still open when the shutdown timeout ends are cut off.
    /// </summary>
    /// <param name="cancellationToken">
    /// Cuts off open requests at once; until then, the web server's shutdown timeout (<see cref="HostOptions.ShutdownTimeout"/>,
    /// 30 seconds unless <c>shutdownTimeoutSeconds</c> is set) applies.
    /// </param>
    /// <returns>A task that completes when everything has stopped.</returns>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        using var timeout = ShutdownTimeout();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        if (_serverStarted)
        {
            await _listener.Services.GetRequiredService<IServer>().StopAsync(stopping.Token);
            _serverStarted = false;
        }

        await StopServicesAsync(stopping.Token);
    }

    /// <summary>
    /// Runs every service until the process is asked to stop, <paramref name="cancellationToken"/> is cancelled, or a
    /// service stops on its own.
    /// </summary>
    /// <param name="cancellationToken">Stops the host.</param>
    /// <returns>A task that completes when everything has stopped.</returns>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        using var signalled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var interrupt = PosixSignalRegistration.Create(PosixSignal.SIGINT, Stop);
        using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);

        await StartAsync(signalled.Token);
        await _stopped.Task.WaitAsync(signalled.Token).ContinueWith(_ => { }, TaskScheduler.Default);
        await StopAsync();

        void Stop(PosixSignalContext context)
        {
            context.Cancel = true;
            signalled.Cancel();
        }
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        foreach (var service in _services)
        {
            await service.DisposeAsync();
        }

        await _listener.DisposeAsync();
    }

    private static IConfigurationRoot OwnConfiguration(IEnumerable<IConfigurationSource> sources)
    {
        var builder = new ConfigurationBuilder();
        foreach (var source in sources)
        {
            builder.Add(source);
        }

        return builder.Build();
    }

    private CancellationTokenSource ShutdownTimeout() =>
        new(_listener.Services.GetRequiredService<IOptions<HostOptions>>().Value.ShutdownTimeout);

    private async Task StopServicesAsync(CancellationToken cancellationToken) =>
        await Task.WhenAll(_services.Select(service => service.StopAsync(cancellationToken)));
}

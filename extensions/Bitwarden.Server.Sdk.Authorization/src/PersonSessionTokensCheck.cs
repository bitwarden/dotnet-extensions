using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Authorization;

/// <summary>
/// Builds a product service's Bearer scheme options once the host has started, so a scheme the person check can't hook
/// (<see cref="PersonSessionTokens"/>) stops the service then, not at its first request.
/// </summary>
/// <remarks>
/// After every hosted service has started rather than before, because a service may configure the scheme from
/// something a hosted service prepares, such as signing keys read once its database is migrated.
/// </remarks>
/// <param name="identity">Which service this is: only a product service's scheme is checked.</param>
/// <param name="options">The Bearer scheme's options.</param>
internal sealed class PersonSessionTokensCheck(IServiceIdentity identity, IOptionsMonitor<JwtBearerOptions> options)
    : IHostedLifecycleService
{
    /// <inheritdoc />
    /// <exception cref="InvalidOperationException">
    /// A product service's Bearer scheme sets <c>EventsType</c>, or its <c>Events</c> overrides <c>MessageReceived</c>,
    /// <c>TokenValidated</c> or <c>AuthenticationFailed</c>.
    /// </exception>
    public Task StartedAsync(CancellationToken cancellationToken)
    {
        if (identity.IsProductService)
        {
            _ = options.Get(JwtBearerDefaults.AuthenticationScheme);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <inheritdoc />
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// What a <see cref="SingleProcessHost"/> adds to one service while building it: its settings, and what the host
/// shares or replaces once the service has made its own registrations.
/// </summary>
/// <param name="Settings">Adds the service's own settings, after its own configuration sources.</param>
/// <param name="Compose">
/// Runs on the service's registrations after every one of its own, given the service's configuration.
/// </param>
internal sealed record SingleProcessComposition(
    Action<IConfigurationBuilder> Settings, Action<IServiceCollection, IConfiguration> Compose);

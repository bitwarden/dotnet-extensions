using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// A service a <see cref="SingleProcessHost"/> runs, and where its own settings come from.
/// </summary>
/// <param name="Service">The service.</param>
/// <param name="Settings">
/// Adds the service's settings, for example its own settings file. Only this service reads them: the process
/// environment holds none, so one service never sees another's.
/// </param>
public sealed record SingleProcessService(Service Service, Action<IConfigurationBuilder> Settings);

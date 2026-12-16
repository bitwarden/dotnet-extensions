using Microsoft.Extensions.Hosting;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// A service's lifetime in a single process: the host handles the process's signals and stops every service, so no
/// service listens for them itself.
/// </summary>
internal sealed class ServiceLifetime : IHostLifetime
{
    public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

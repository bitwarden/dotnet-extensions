using Bitwarden.Server.Sdk.Environment;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Holds hosted consumers back until the service has provisioned its topology. Open from the start when
/// the service doesn't provision.
/// </summary>
internal sealed class TopologyGate
{
    private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <param name="options">Which broker, and whether the service provisions.</param>
    /// <param name="services">
    /// Gives <see cref="IBitwardenEnvironment"/>, read only when <see cref="MessagingOptions.AutoProvisionTopology"/>
    /// is unset.
    /// </param>
    public TopologyGate(IOptions<MessagingOptions> options, IServiceProvider services)
    {
        Provisions = TopologyStartupService.ShouldProvision(options.Value, () => services.GetRequiredService<IBitwardenEnvironment>());
        if (!Provisions)
        {
            _open.TrySetResult();
        }
    }

    /// <summary>
    /// Whether this service creates its topology as it starts.
    /// </summary>
    public bool Provisions { get; }

    public void Open() => _open.TrySetResult();

    public Task WaitAsync(CancellationToken cancellationToken) => _open.Task.WaitAsync(cancellationToken);
}

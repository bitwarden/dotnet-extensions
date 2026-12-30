using System.Collections.Concurrent;
using Bitwarden.Server.Sdk.Environment;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Holds each hosted consumer back until the service has provisioned the subscription or command queue it
/// reads. Open from the start when the service doesn't provision.
/// </summary>
internal sealed class TopologyGate
{
    private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly ConcurrentDictionary<string, TaskCompletionSource> _sources = new(StringComparer.Ordinal);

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

    /// <summary>
    /// Releases every consumer.
    /// </summary>
    public void Open() => _open.TrySetResult();

    /// <summary>
    /// Releases the consumers of one topic subscription or command queue.
    /// </summary>
    public void Open(string source) => Source(source).TrySetResult();

    public Task WaitAsync(string source, CancellationToken cancellationToken) =>
        Task.WhenAny(_open.Task, Source(source).Task).WaitAsync(cancellationToken);

    private TaskCompletionSource Source(string source) =>
        _sources.GetOrAdd(source, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
}

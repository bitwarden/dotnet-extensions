namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Checks or creates a service's topology on one kind of broker.
/// </summary>
/// <remarks>
/// Each method reports an object as soon as its outcome is known, so the outcomes read before a failure
/// still stand. A broker that can't be reached throws its client's exception.
/// </remarks>
internal interface IBrokerTopology
{
    /// <summary>
    /// Checks that everything the service needs exists and that the service may use it. Changes nothing.
    /// </summary>
    IAsyncEnumerable<TopologyOutcome> CheckAsync(ExpectedTopology expected, CancellationToken cancellationToken);

    /// <summary>
    /// Creates what the service owns and is missing, and leaves what exists alone.
    /// </summary>
    IAsyncEnumerable<TopologyOutcome> ProvisionAsync(ExpectedTopology expected, CancellationToken cancellationToken);

    /// <summary>
    /// Checks that a provisioning service can send to other services' command queues.
    /// </summary>
    IAsyncEnumerable<TopologyOutcome> CheckSentToAsync(IEnumerable<string> queues, CancellationToken cancellationToken);
}

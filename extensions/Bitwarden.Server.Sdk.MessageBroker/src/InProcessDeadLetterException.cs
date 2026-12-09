namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// A receiving consumer dead-lettered a message sent in process. Sending it again can't succeed, so an outbox sets it
/// aside for investigation; every other receiver has already handled it.
/// </summary>
internal sealed class InProcessDeadLetterException(string messageId, IReadOnlyList<string> queues)
    : Exception($"Message '{messageId}' was dead-lettered by {string.Join(", ", queues)}; every other receiver handled it.")
{
    /// <summary>
    /// The subscriptions or command queue that dead-lettered it.
    /// </summary>
    public IReadOnlyList<string> Queues { get; } = queues;
}

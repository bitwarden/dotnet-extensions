namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// A message sent in process wasn't handled by every receiving consumer: one asked to try it again, or hadn't settled
/// it in time. Sending it again later can succeed.
/// </summary>
internal sealed class InProcessDeliveryException : Exception
{
    private InProcessDeliveryException(string message, IReadOnlyList<string> queues)
        : base(message)
    {
        Queues = queues;
    }

    /// <summary>
    /// The subscriptions or command queue that haven't handled it.
    /// </summary>
    public IReadOnlyList<string> Queues { get; }

    /// <summary>
    /// The consumers of <paramref name="queues"/> asked to try <paramref name="messageId"/> again.
    /// </summary>
    public static InProcessDeliveryException Requeued(string messageId, IReadOnlyList<string> queues) =>
        new($"Message '{messageId}' is to be sent again: {string.Join(", ", queues)} asked to try it later.", queues);

    /// <summary>
    /// The consumers of <paramref name="queues"/> didn't settle <paramref name="messageId"/> within
    /// <paramref name="timeout"/>.
    /// </summary>
    public static InProcessDeliveryException NotSettled(
        string messageId, IReadOnlyList<string> queues, TimeSpan timeout) =>
        new($"Message '{messageId}' is to be sent again: {string.Join(", ", queues)} didn't handle it within "
            + $"{timeout.TotalSeconds:0.###} seconds. Check that those services are running and their consumers aren't "
            + "stuck.", queues);
}

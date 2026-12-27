namespace Bitwarden.Server.Sdk.MessageBroker;

/// <summary>
/// How a receiving service's consumer settled a message <see cref="InProcessMessaging"/> handed it.
/// </summary>
internal enum InProcessOutcome
{
    /// <summary>
    /// Handled: the queue is done with it.
    /// </summary>
    Completed,

    /// <summary>
    /// To be tried again: the sender keeps it and sends it again later.
    /// </summary>
    Requeued,

    /// <summary>
    /// Refused for good: the sender sets it aside for investigation.
    /// </summary>
    DeadLettered,
}

using System.Runtime.CompilerServices;
using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.MessageBroker;

/// <summary>
/// One subscription or command queue of <see cref="InProcessMessaging"/>: the messages handed to it, waiting for the
/// receiving service's consumer, which reads them as it would a broker's.
/// </summary>
internal sealed class InProcessQueue(string name) : IMessageReceiver
{
    private readonly Channel<ReceivedMessage> _messages = Channel.CreateUnbounded<ReceivedMessage>(
        new UnboundedChannelOptions { SingleReader = false, SingleWriter = false });

    /// <summary>
    /// <c>{topic}/{subscription}</c> for a subscription, the queue's name for a command queue.
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// Hands <paramref name="message"/> to the queue's consumer.
    /// </summary>
    public ValueTask WriteAsync(ReceivedMessage message, CancellationToken cancellationToken) =>
        _messages.Writer.WriteAsync(message, cancellationToken);

    public async IAsyncEnumerable<ReceivedMessage> ReceiveAsync(
        Action onSubscribed, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        onSubscribed();
        while (await _messages.Reader.WaitToReadAsync(cancellationToken))
        {
            while (_messages.Reader.TryRead(out var message))
            {
                yield return message;
            }
        }
    }
}

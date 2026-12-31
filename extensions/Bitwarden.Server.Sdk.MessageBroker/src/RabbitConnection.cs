using Bitwarden.Server.Sdk.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Manages the shared Rabbit <see cref="IConnection"/> for the lifetime of the host, opening it
/// again on demand whenever it is not open.
/// </summary>
internal sealed class RabbitConnection : IHostedService, IAsyncDisposable
{
    /// <summary>
    /// How long one attempt to connect may take; shorter than the client's 30-second default.
    /// </summary>
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(5);

    private readonly IOptions<MessagingOptions> _options;
    private readonly IOptions<RabbitTls> _tls;
    private readonly object _sync = new();
    private IConnection? _connection;
    private Task<IConnection>? _connecting;

    private readonly CancellationTokenSource _closed = new();
    private volatile bool _isClosing;

    public RabbitConnection(IOptions<MessagingOptions> options, IOptions<RabbitTls> tls)
    {
        _options = options;
        _tls = tls;
    }

    /// <summary>
    /// True once the connection has started to close. Subscribers read it to tell a shutdown from
    /// a broker failure, whatever the Rabbit client surfaces while the connection closes.
    /// </summary>
    public bool IsClosing => _isClosing;

    /// <summary>
    /// Cancelled when the connection starts to close.
    /// </summary>
    public CancellationToken Closed => _closed.Token;

    /// <summary>
    /// Returns the shared connection, opening it first if it isn't open. Concurrent callers share one
    /// attempt to connect; a failed attempt throws the client's exception and the next call tries again.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The connection has been closed with the host.</exception>
    public Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken = default)
    {
        Task<IConnection> attempt;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_isClosing, this);
            if (_connection is { IsOpen: true } open)
            {
                return Task.FromResult(open);
            }

            if (_connecting is null || _connecting.IsCompleted)
            {
                _connecting = ConnectAsync(TakeDeadConnection());
            }

            attempt = _connecting;
        }
        return attempt.WaitAsync(cancellationToken);
    }

    /// <summary>
    /// Opens the connection if a RabbitMQ URI is configured.
    /// </summary>
    /// <remarks>
    /// The host still starts if the broker can't be reached. Until it can, publishers throw
    /// <see cref="Bitwarden.Server.Sdk.MessageBroker.BrokerUnavailableException"/> and hosted consumers keep trying
    /// to subscribe, because each <see cref="GetConnectionAsync"/> call tries to connect again.
    /// </remarks>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(_options.Value.RabbitUri))
        {
            return;
        }

        try
        {
            await GetConnectionAsync(cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// Closes the connection.
    /// </summary>
    /// <remarks>
    /// Cancels <see cref="Closed"/> first, so a connection attempt still under way, or a call waiting
    /// for the broker's reply, ends at once rather than holding up shutdown. <see cref="Closed"/>
    /// stays readable afterwards, so a subscriber that starts after the connection closed still sees it
    /// cancelled.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        IConnection? connection;
        lock (_sync)
        {
            _isClosing = true;
            connection = _connection;
            _connection = null;
        }

        _closed.Cancel();

        if (connection is not null)
        {
            await connection.DisposeAsync();
        }
    }

    // Called under _sync: a connection the broker closed is replaced, and disposed off the lock.
    private IConnection? TakeDeadConnection()
    {
        var dead = _connection;
        _connection = null;
        return dead;
    }

    private async Task<IConnection> ConnectAsync(IConnection? dead)
    {
        // Called under _sync: yield so the work below runs off the lock.
        await Task.Yield();

        if (dead is not null)
        {
            // Disposing a dead connection can fail, and it holds nothing to recover.
            try
            {
                await dead.DisposeAsync();
            }
            catch (Exception)
            {
            }
        }

        var factory = new ConnectionFactory
        {
            Uri = new Uri(_options.Value.RabbitUri!),
            RequestedConnectionTimeout = ConnectTimeout,
            // This class reconnects on demand; the client's recovery would restore stale channels.
            AutomaticRecoveryEnabled = false,
            TopologyRecoveryEnabled = false,
        };
        // A broker the deployment runs itself presents a certificate from its internal authorities, which the client then
        // trusts in place of the system's roots. Any other broker, such as one a customer runs, keeps the system's roots.
        if (factory.Ssl.Enabled && _options.Value.TrustInternalAuthorities)
        {
            var policy = InternalTls.ChainPolicy(_tls.Value.Authorities);
            factory.Ssl.CertificateValidationCallback = (_, certificate, chain, errors) => RabbitTls.Trusts(policy, certificate, chain, errors);
        }
        // Not the caller's token: other callers share this attempt. Closing the connection ends it.
        var connection = await factory.CreateConnectionAsync(_closed.Token);
        lock (_sync)
        {
            if (!_isClosing)
            {
                _connection = connection;
                return connection;
            }
        }
        await connection.DisposeAsync();
        throw new ObjectDisposedException(nameof(RabbitConnection));
    }
}

using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography.X509Certificates;

namespace Bitwarden.Server.Sdk.Http.Tests;

/// <summary>
/// A network where each name resolves to the addresses given for it and no other name resolves, and where every
/// connection a <see cref="Sender"/> opens, whatever it is for, reaches <paramref name="server"/>; keeping the names
/// asked for and the endpoints connected to.
/// </summary>
internal sealed class FakeNetwork(ScriptedServer? server, params (string Name, string[] Addresses)[] names) : SsrfResolver
{
    public List<string> Resolved { get; } = [];

    /// <summary>
    /// Each endpoint a <see cref="Sender"/> connected to, as the handler named it.
    /// </summary>
    public List<DnsEndPoint> Opened { get; } = [];

    public override Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken)
    {
        Resolved.Add(host);
        return names.FirstOrDefault(name => name.Name == host) is { Addresses: { } addresses }
            ? Task.FromResult(addresses.Select(IPAddress.Parse).ToArray())
            : throw new SocketException((int)SocketError.HostNotFound);
    }

    /// <summary>
    /// A <see cref="SocketsHttpHandler"/> set up as <see cref="SsrfPrimaryHandlerFilter"/> sets one up, connecting
    /// through this network, through <paramref name="proxy"/> or else directly.
    /// </summary>
    public SocketsHttpHandler Sender(IWebProxy? proxy = null)
    {
        var sender = Handler(proxy);
        sender.AllowAutoRedirect = false;
        sender.UseCookies = false;
        sender.SslOptions.CertificateChainPolicy = new X509ChainPolicy { DisableCertificateDownloads = true };
        return sender;
    }

    /// <summary>
    /// A <see cref="SocketsHttpHandler"/> as a client would configure one, connecting through this network, through
    /// <paramref name="proxy"/> or else directly; its redirects and cookies left for the guard to turn off.
    /// </summary>
    public SocketsHttpHandler Handler(IWebProxy? proxy = null) => new()
    {
        UseProxy = proxy is not null,
        Proxy = proxy,
        ConnectCallback = ConnectAsync,
    };

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        Opened.Add(context.DnsEndPoint);
        if (server is null)
        {
            throw new SocketException((int)SocketError.ConnectionRefused);
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        await socket.ConnectAsync(IPAddress.Loopback, server.Port, cancellationToken);
        return new NetworkStream(socket, ownsSocket: true);
    }
}

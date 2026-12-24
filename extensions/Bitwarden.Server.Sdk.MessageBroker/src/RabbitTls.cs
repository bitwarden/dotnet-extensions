using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Bitwarden.Server.Sdk.Http;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// The internal certificate authorities an <c>amqps</c> broker's certificate is checked against when
/// <see cref="MessagingOptions.TrustInternalAuthorities"/> is set: those named in <c>Tls:CertificateAuthorities</c>, the
/// deployment's own services' (<see cref="InternalTls"/>).
/// </summary>
internal sealed class RabbitTls
{
    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";

    /// <summary>
    /// The authorities read from <c>Tls:CertificateAuthorities</c>; none when no file is named.
    /// </summary>
    public X509Certificate2Collection Authorities { get; set; } = [];

    /// <summary>
    /// Whether a broker's certificate is trusted: it names the host the client dialed, it is issued for server
    /// authentication, and it chains to one of the authorities in <paramref name="policy"/>
    /// (<see cref="InternalTls.ChainPolicy"/>), through any intermediate the broker sent, never to one of the system's
    /// roots.
    /// </summary>
    public static bool Trusts(X509ChainPolicy policy, X509Certificate? certificate, X509Chain? presented, SslPolicyErrors errors)
    {
        if (certificate is null
            || errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable)
            || errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
        {
            return false;
        }

        using var chain = new X509Chain { ChainPolicy = policy.Clone() };
        chain.ChainPolicy.ApplicationPolicy.Add(new Oid(ServerAuthentication));
        if (presented is not null)
        {
            chain.ChainPolicy.ExtraStore.AddRange(presented.ChainPolicy.ExtraStore);
        }

        return chain.Build(certificate as X509Certificate2 ?? new X509Certificate2(certificate));
    }
}

using System.Globalization;
using System.Security.Cryptography.X509Certificates;
using Bitwarden.Server.Sdk.Http;
using Microsoft.Extensions.Configuration;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// The web server's endpoints for every service in the process: each service's addresses, each HTTPS one with that
/// service's own certificate, chosen as the service's own server would choose it.
/// </summary>
internal sealed class Listeners
{
    private const string DefaultCertificate = "Kestrel:Certificates:Default";

    /// <summary>
    /// The web server's <c>Kestrel:Endpoints</c> settings.
    /// </summary>
    public Dictionary<string, string?> Settings { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The endpoints whose certificate a service gives through <c>Tls:ServerCertificate</c>, which settings can't carry.
    /// </summary>
    public Dictionary<string, X509Certificate2> Certificates { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Adds the endpoints of service <paramref name="name"/>, and records which service each port belongs to.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// The service listens on no address, on something that isn't an address, on port 0, on a port another service
    /// listens on, or on HTTPS with no certificate.
    /// </exception>
    public void Add(string name, IConfiguration configuration, ServiceServer server, Dictionary<int, ServiceServer> servers)
    {
        var tlsCertificate = (configuration.GetSection(InternalTls.Section).Get<ServiceTls>() ?? new ServiceTls())
            .LoadServerCertificate();

        // Kestrel's precedence: the service's named endpoints when it has any, otherwise its urls or ports.
        var endpoints = configuration.GetSection("Kestrel:Endpoints").GetChildren()
            .Where(endpoint => endpoint["Url"] is not null)
            .Select(endpoint => (Key: endpoint.Key, Url: endpoint["Url"]!, Section: (IConfigurationSection?)endpoint))
            .ToList();
        if (endpoints.Count == 0)
        {
            endpoints = InternalTlsServer.ConfiguredAddresses(configuration)
                .Select((url, addressIndex) => (Key: addressIndex.ToString(CultureInfo.InvariantCulture), Url: url, Section: (IConfigurationSection?)null))
                .ToList();
        }

        if (endpoints.Count == 0)
        {
            throw new InvalidOperationException(
                $"The service '{name}' listens on no address. Set its 'urls' setting, for example "
                + "'https://+:5001', in its own settings.");
        }

        foreach (var (key, url, section) in endpoints)
        {
            var port = InternalTlsServer.PortOf(url) ?? throw new InvalidOperationException(
                $"The service '{name}' listens on '{url}', which isn't an address. Give it as 'https://+:5001'.");

            // The web server tells services apart by the port a request arrives on, so each needs one it knows.
            if (port == 0)
            {
                throw new InvalidOperationException(
                    $"The service '{name}' listens on '{url}', on port 0, which picks a port only when the web server "
                    + "starts. Give the service a fixed port, for example 'https://+:5001'.");
            }

            if (!servers.TryAdd(port, server))
            {
                throw new InvalidOperationException(
                    $"The service '{name}' listens on port {port}, which another service in this process already "
                    + "listens on. Give each service its own port.");
            }

            var endpoint = $"{name}-{key}";
            var prefix = $"Kestrel:Endpoints:{endpoint}";
            Settings[$"{prefix}:Url"] = url;
            if (section is not null)
            {
                Copy(section, prefix);
            }

            if (!url.StartsWith("https", StringComparison.OrdinalIgnoreCase)
                || (section is not null && section.GetSection("Certificate").Exists()))
            {
                continue;
            }

            // As the service's own server: its Tls:ServerCertificate, otherwise its default certificate. Never a
            // development certificate, which would answer as some other party.
            if (tlsCertificate is not null)
            {
                Certificates[endpoint] = tlsCertificate;
            }
            else if (configuration.GetSection(DefaultCertificate).Exists())
            {
                Copy(configuration.GetSection(DefaultCertificate), $"{prefix}:Certificate");
            }
            else
            {
                throw new InvalidOperationException(
                    $"The service '{name}' listens on '{url}' with no certificate of its own. Set its "
                    + $"'{InternalTls.Section}:ServerCertificate' and '{InternalTls.Section}:ServerKey', or its "
                    + $"'{DefaultCertificate}:Path', in its own settings.");
            }
        }
    }

    private void Copy(IConfigurationSection from, string to)
    {
        foreach (var (key, value) in from.AsEnumerable(makePathsRelative: true))
        {
            if (value is not null)
            {
                Settings[$"{to}:{key}"] = value;
            }
        }
    }
}

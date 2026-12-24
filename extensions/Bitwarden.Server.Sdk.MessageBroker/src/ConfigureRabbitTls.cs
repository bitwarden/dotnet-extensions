using Bitwarden.Server.Sdk.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Reads the named files from the host's configuration, when it has one. A file that can't be read throws.
/// </summary>
internal sealed class ConfigureRabbitTls(IServiceProvider services) : IConfigureOptions<RabbitTls>
{
    // Read by hand rather than bound: the setting belongs to the host, not to MessagingOptions, which callers bind from
    // a section of their own. Tls:CertificateAuthorities:0, :1, ...
    public void Configure(RabbitTls options)
    {
        if (services.GetService(typeof(IConfiguration)) is not IConfiguration configuration)
        {
            return;
        }

        options.Authorities = new InternalTls
        {
            CertificateAuthorities =
            [
                .. configuration.GetSection($"{InternalTls.Section}:{nameof(InternalTls.CertificateAuthorities)}")
                    .GetChildren()
                    .Select(child => child.Value)
                    .OfType<string>(),
            ],
        }.LoadAuthorities();
    }
}

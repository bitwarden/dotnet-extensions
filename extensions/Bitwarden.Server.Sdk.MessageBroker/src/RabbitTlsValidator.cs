using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Refuses to start a host with <see cref="MessagingOptions.TrustInternalAuthorities"/> set when
/// <c>Tls:CertificateAuthorities</c> names no authority, or names a file that can't be read as one.
/// </summary>
internal sealed class RabbitTlsValidator(IOptions<RabbitTls> tls) : IValidateOptions<MessagingOptions>
{
    internal const string NoAuthority =
        $"MessageBroker's {nameof(MessagingOptions.TrustInternalAuthorities)} is set, but Tls:CertificateAuthorities names no authority; " +
        "name the file holding the authority the broker's certificate chains to.";

    public ValidateOptionsResult Validate(string? name, MessagingOptions options)
    {
        if (!options.TrustInternalAuthorities)
        {
            return ValidateOptionsResult.Success;
        }

        try
        {
            return tls.Value.Authorities.Count == 0
                ? ValidateOptionsResult.Fail(NoAuthority)
                : ValidateOptionsResult.Success;
        }
        catch (InvalidOperationException exception)
        {
            return ValidateOptionsResult.Fail(exception.Message);
        }
    }
}

using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Refuses <see cref="MessagingOptions"/> that select more than one broker, that trust internal authorities for a broker
/// not reached over TLS, or that set a limit out of range.
/// </summary>
internal sealed class MessagingOptionsValidator : IValidateOptions<MessagingOptions>
{
    public ValidateOptionsResult Validate(string? name, MessagingOptions options)
    {
        if (options.UsesAzureServiceBus && !string.IsNullOrEmpty(options.RabbitUri))
        {
            return ValidateOptionsResult.Fail(
                "Both Azure Service Bus and " +
                $"{nameof(MessagingOptions.RabbitUri)} are configured; " +
                "only one messaging backend can be active at a time.");
        }

        if (!string.IsNullOrEmpty(options.AzureServiceBusConnectionString) &&
            !string.IsNullOrEmpty(options.AzureServiceBusFullyQualifiedNamespace))
        {
            return ValidateOptionsResult.Fail(
                $"Both {nameof(MessagingOptions.AzureServiceBusConnectionString)} and " +
                $"{nameof(MessagingOptions.AzureServiceBusFullyQualifiedNamespace)} are configured; " +
                "set the connection string for a shared access key or the namespace for a token credential, not both.");
        }

        if (options.TrustInternalAuthorities
            && !(Uri.TryCreate(options.RabbitUri, UriKind.Absolute, out var rabbit) && rabbit.Scheme == "amqps"))
        {
            return ValidateOptionsResult.Fail(
                $"{nameof(MessagingOptions.TrustInternalAuthorities)} is set, but {nameof(MessagingOptions.RabbitUri)} isn't an amqps address; " +
                "set an amqps RabbitUri for a broker that serves a certificate from an internal authority.");
        }

        if (options.MaxLockRenewalDuration < TimeSpan.Zero)
        {
            return ValidateOptionsResult.Fail(
                $"{nameof(MessagingOptions.MaxLockRenewalDuration)} cannot be negative.");
        }

        if (options.MaxDeliveryCount < 1)
        {
            return ValidateOptionsResult.Fail(
                $"{nameof(MessagingOptions.MaxDeliveryCount)} must be at least 1.");
        }

        return ValidateOptionsResult.Success;
    }
}

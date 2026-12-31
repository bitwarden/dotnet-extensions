using Bitwarden.Server.Sdk.Resources;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers the services <see cref="EncryptedAttribute"/> uses.
/// </summary>
public static class EncryptedStringFormatServiceCollectionExtensions
{
    /// <summary>
    /// Adds the default <see cref="IEncryptedStringFormat"/> and <see cref="IUnsignedSharedKeyFormat"/>, each unless one
    /// is already registered.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddEncryptedStringFormat(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IEncryptedStringFormat, EncryptedStringFormat>();
        services.TryAddSingleton<IUnsignedSharedKeyFormat, UnsignedSharedKeyFormat>();
        return services;
    }
}

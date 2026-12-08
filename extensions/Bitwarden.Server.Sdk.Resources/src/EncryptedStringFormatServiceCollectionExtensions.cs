using Bitwarden.Server.Sdk.Resources;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers the check <see cref="EncryptedAttribute.WellFormed"/> makes.
/// </summary>
public static class EncryptedStringFormatServiceCollectionExtensions
{
    /// <summary>
    /// Adds the server's own <see cref="IEncryptedStringFormat"/>, which accepts exactly what the server accepts.
    /// </summary>
    /// <remarks>
    /// An <see cref="IEncryptedStringFormat"/> registered before this call is kept. One registered after it wins, as the
    /// later registration does.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddEncryptedStringFormat(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IEncryptedStringFormat, EncryptedStringFormat>();
        return services;
    }
}

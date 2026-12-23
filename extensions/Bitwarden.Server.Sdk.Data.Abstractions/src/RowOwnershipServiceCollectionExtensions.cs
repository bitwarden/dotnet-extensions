using Bitwarden.Server.Sdk.Data;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Registers the owner restricted queries are narrowed to.
/// </summary>
public static class RowOwnershipServiceCollectionExtensions
{
    /// <summary>
    /// Adds an <see cref="IRowOwnership"/> that reads the owner from the current request's context, and refuses when
    /// there is none.
    /// </summary>
    /// <remarks>
    /// An <see cref="IRowOwnership"/> registered before this call is kept. One registered after it wins, as the later
    /// registration does.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection.</returns>
    public static IServiceCollection AddRowOwnership(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddSingleton<IRowOwnership, DefaultRowOwnership>();
        return services;
    }
}

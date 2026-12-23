using System.Collections.Concurrent;
using System.Reflection;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Derives a resource's <c>type</c> from its .NET type name.
/// </summary>
/// <remarks>
/// The name in kebab-case, never pluralized: the API standards require the singular, even where the
/// path is plural. <see cref="ResourceTypeAttribute"/> overrides it.
/// </remarks>
internal static class ResourceTypes
{
    private static readonly ConcurrentDictionary<Type, string> Cache = new();

    /// <summary>
    /// Returns the resource type for <paramref name="resourceType"/>.
    /// </summary>
    public static string For(Type resourceType) => Cache.GetOrAdd(resourceType, Derive);

    /// <summary>
    /// Turns <c>ApiKey</c> into <c>api-key</c>, leaving acronym runs intact.
    /// </summary>
    /// <remarks>
    /// A name already in kebab-case is returned unchanged.
    /// </remarks>
    internal static string KebabCase(string name) => PascalCaseWords.Separate(name, '-').ToLowerInvariant();

    private static string Derive(Type resourceType)
    {
        var declared = resourceType.GetCustomAttribute<ResourceTypeAttribute>()?.Type;
        return string.IsNullOrWhiteSpace(declared) ? KebabCase(resourceType.Name) : declared;
    }
}

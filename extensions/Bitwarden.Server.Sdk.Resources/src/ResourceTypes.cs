using System.Collections.Concurrent;
using System.Reflection;
using System.Text;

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
    internal static string KebabCase(string name)
    {
        var builder = new StringBuilder(name.Length + 4);

        for (var position = 0; position < name.Length; position++)
        {
            var current = name[position];

            // A boundary sits before an upper-case letter that follows a lower-case one or a digit
            // ("ApiKey"), and before the last upper-case letter of a run that begins a new word
            // ("SsoConfig" rather than "s-s-o-config").
            var followsLower = position > 0 && (char.IsLower(name[position - 1]) || char.IsDigit(name[position - 1]));
            var endsAcronym = position > 0 && position + 1 < name.Length
                && char.IsUpper(name[position - 1]) && char.IsUpper(current) && char.IsLower(name[position + 1]);

            if (char.IsUpper(current) && (followsLower || endsAcronym))
            {
                builder.Append('-');
            }

            builder.Append(char.ToLowerInvariant(current));
        }

        return builder.ToString();
    }

    private static string Derive(Type resourceType)
    {
        var declared = resourceType.GetCustomAttribute<ResourceTypeAttribute>()?.Type;
        return string.IsNullOrWhiteSpace(declared) ? KebabCase(resourceType.Name) : declared;
    }
}

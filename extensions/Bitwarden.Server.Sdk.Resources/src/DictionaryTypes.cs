using System.Collections;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Recognizes dictionary types and the type of their values.
/// </summary>
internal static class DictionaryTypes
{
    /// <summary>
    /// Whether the type is a dictionary, generic or not.
    /// </summary>
    public static bool IsDictionary(Type type) =>
        typeof(IDictionary).IsAssignableFrom(type) || type.GetInterfaces().Append(type).Any(IsGenericDictionary);

    /// <summary>
    /// The type of a generic dictionary's values, or null when the type is not one.
    /// </summary>
    public static Type? ValueTypeOf(Type type) =>
        type.GetInterfaces().Append(type).FirstOrDefault(IsGenericDictionary)?.GetGenericArguments()[1];

    private static bool IsGenericDictionary(Type type) =>
        type.IsGenericType
        && (type.GetGenericTypeDefinition() == typeof(IDictionary<,>)
            || type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>));
}

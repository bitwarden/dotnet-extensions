using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// The request bodies of the bulk operations and search.
/// </summary>
internal static class BulkBodies
{
    private static readonly Type[] Targeted = [typeof(BulkUpdate<>), typeof(BulkDelete<>), typeof(BulkAction<>), typeof(BulkAction<,>)];

    private static readonly Type[] Filtered = [.. Targeted, typeof(Search<>)];

    private static readonly Type[] Definitions = [typeof(BulkCreate<>), typeof(BulkReplace<>), .. Filtered];

    /// <summary>
    /// Returns true when the type is one of the bulk bodies, closed over a resource.
    /// </summary>
    /// <param name="type">The type.</param>
    public static bool Contains(Type type) => IsOneOf(Definitions, type);

    /// <summary>
    /// Returns true when the type is one of the bodies that names its resources with <c>ids</c> or <c>filter</c>.
    /// </summary>
    /// <param name="type">The type.</param>
    public static bool ChoosesTargeting(Type type) => IsOneOf(Targeted, type);

    /// <summary>
    /// Returns true when the type is one of the bodies that can carry a filter expression.
    /// </summary>
    /// <param name="type">The type.</param>
    public static bool CarriesFilter(Type type) => IsOneOf(Filtered, type);

    /// <summary>
    /// Returns true when the type is a bulk action whose <c>data</c> is plain input rather than a resource.
    /// </summary>
    /// <param name="type">The type.</param>
    public static bool HasPlainData(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(BulkAction<,>);

    private static bool IsOneOf(Type[] definitions, Type type) =>
        type.IsGenericType && definitions.Contains(type.GetGenericTypeDefinition());
}

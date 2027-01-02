using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// The request bodies of the bulk operations and search.
/// </summary>
internal static class BulkBodies
{
    private static readonly Type[] Definitions =
    [
        typeof(BulkCreate<>), typeof(BulkReplace<>), typeof(BulkUpdate<>), typeof(BulkDelete<>),
        typeof(BulkAction<>), typeof(BulkAction<,>), typeof(Search<>),
    ];

    /// <summary>
    /// Returns true when the type is one of the bulk bodies, closed over a resource.
    /// </summary>
    /// <param name="type">The type.</param>
    public static bool Contains(Type type) =>
        type.IsGenericType && Definitions.Contains(type.GetGenericTypeDefinition());

    /// <summary>
    /// Returns true when the type is a bulk action whose <c>data</c> is plain input rather than a resource.
    /// </summary>
    /// <param name="type">The type.</param>
    public static bool HasPlainData(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(BulkAction<,>);
}

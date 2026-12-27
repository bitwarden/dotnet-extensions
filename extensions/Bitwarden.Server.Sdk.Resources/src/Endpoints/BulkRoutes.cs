namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Builds the absolute route a bulk operation answers on.
/// </summary>
/// <remarks>
/// Absolute (<c>~/</c>) because a route group cannot add a suffix to its own prefix.
/// </remarks>
internal static class BulkRoutes
{
    /// <summary>
    /// The action names that would publish another bulk operation's route.
    /// </summary>
    private static readonly string[] Reserved = ["create", "update", "replace", "delete"];

    public static string For(string collection, string operation)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(collection);

        return $"~/{collection.Trim('/')}:{operation}";
    }

    public static string ForAction(string collection, string action)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(action);

        var name = ResourceTypes.KebabCase(action);

        if (Reserved.Contains(name, StringComparer.Ordinal))
        {
            throw new InvalidOperationException(
                $"'{name}' cannot be the name of a bulk action: it would publish "
                + $"{collection.Trim('/')}:bulk-{name}, which is the bulk {name} operation. "
                + "Bulk actions share a namespace with the other bulk operations.");
        }

        return For(collection, $"bulk-{name}");
    }
}

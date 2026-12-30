namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// Matches an address by the end of its path.
/// </summary>
internal static class PathPattern
{
    /// <summary>
    /// The segments of a path, empty ones left out.
    /// </summary>
    /// <param name="path">The path.</param>
    public static string[] Segments(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Whether an address's path ends with a pattern's segments, ignoring case. A <c>*</c> or a <c>{parameter}</c>
    /// stands for any one segment. A pattern with no segments matches nothing.
    /// </summary>
    /// <param name="address">The address, absolute or relative.</param>
    /// <param name="pattern">The pattern's segments.</param>
    public static bool Matches(Uri? address, string[] pattern)
    {
        if (address is null || pattern.Length == 0)
        {
            return false;
        }

        var path = Segments(address.IsAbsoluteUri ? address.AbsolutePath : address.OriginalString.Split('?')[0]);
        var offset = path.Length - pattern.Length;

        return offset >= 0
            && pattern.Index().All(wanted =>
                IsWildcard(wanted.Item) || string.Equals(wanted.Item, path[offset + wanted.Index], StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Whether a pattern's segment stands for any segment.
    /// </summary>
    /// <param name="segment">The pattern's segment.</param>
    public static bool IsWildcard(string segment) => segment is "*" or ['{', _, .., '}'];
}

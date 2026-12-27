namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A search of a collection by expression.
/// </summary>
/// <typeparam name="T">The resource being searched.</typeparam>
public sealed record Search<T> where T : Resource
{
    /// <summary>
    /// The expression the returned resources match.
    /// </summary>
    public required Query Filter { get; init; }
}

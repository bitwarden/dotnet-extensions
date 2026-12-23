namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Where the rest of a collection is.
/// </summary>
/// <remarks>
/// A link is null when there is no such page, as <see cref="Prev"/> is on the first page.
/// </remarks>
public sealed record PageLinks
{
    /// <summary>
    /// The first page.
    /// </summary>
    public string? First { get; init; }

    /// <summary>
    /// The page before this one.
    /// </summary>
    public string? Prev { get; init; }

    /// <summary>
    /// The page after this one.
    /// </summary>
    public string? Next { get; init; }

    /// <summary>
    /// The last page.
    /// </summary>
    public string? Last { get; init; }
}

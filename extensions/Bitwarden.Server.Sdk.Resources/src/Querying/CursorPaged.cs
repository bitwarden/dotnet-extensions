namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A page of resources, and the cursor for the next one.
/// </summary>
/// <typeparam name="T">The resource.</typeparam>
/// <param name="Items">The resources on this page.</param>
/// <param name="Cursor">The start of the next page, or null when this is the last.</param>
public readonly record struct CursorPaged<T>(IReadOnlyList<T> Items, string? Cursor)
{
    /// <summary>
    /// True when another page follows this one.
    /// </summary>
    public bool HasMore => Cursor is not null;
}

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// One field of a sort, and the direction it is ordered in.
/// </summary>
/// <param name="Field">
/// The field's published name in a sort bound from a request. In a sort built with <see cref="Sort.By"/>, the
/// name of the entity's property.
/// </param>
/// <param name="Direction">The direction it is ordered in.</param>
public readonly record struct SortBy(string Field, SortDirection Direction)
{
    /// <summary>
    /// True when the field is ordered largest first.
    /// </summary>
    public bool IsDescending => Direction == SortDirection.Descending;

    /// <summary>
    /// Orders a field smallest first.
    /// </summary>
    /// <param name="field">The entity property's name, for a sort built with <see cref="Sort.By"/>.</param>
    public static SortBy Ascending(string field) => new(field, SortDirection.Ascending);

    /// <summary>
    /// Orders a field largest first.
    /// </summary>
    /// <param name="field">The entity property's name, for a sort built with <see cref="Sort.By"/>.</param>
    public static SortBy Descending(string field) => new(field, SortDirection.Descending);

    /// <summary>
    /// Renders the field the way a caller writes it: <c>email</c>, or <c>-email</c>.
    /// </summary>
    public override string ToString() => IsDescending ? $"-{Field}" : Field;
}

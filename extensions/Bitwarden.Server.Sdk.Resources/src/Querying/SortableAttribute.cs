
namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Marks a field a caller may sort a collection by.
/// </summary>
/// <remarks>
/// <para>
/// Exactly one sortable field must set <see cref="Default"/>.
/// </para>
/// <para>
/// On the resource itself rather than on a property, the attribute names an inherited field, such
/// as <see cref="Resource.CreatedAt"/>.
/// </para>
/// <example>
/// <code>
/// [Sortable(nameof(CreatedAt), Default = true)]
/// public sealed record User : Resource
/// {
///     [Sortable]
///     public string Email { get; init; }
/// }
/// </code>
/// </example>
/// </remarks>
/// <param name="field">
/// The inherited property this marks sortable. Only when the attribute is on the resource: a
/// property marks itself, and naming a second field there is an error.
/// </param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, AllowMultiple = true)]
public sealed class SortableAttribute(string? field = null) : Attribute
{
    /// <summary>
    /// The inherited property this marks sortable, when declared on the resource.
    /// </summary>
    public string? Field { get; } = field;

    /// <summary>
    /// Whether this is the field a collection is ordered by when the caller does not ask.
    /// </summary>
    public bool Default { get; init; }

    /// <summary>
    /// Whether the default order runs largest first.
    /// </summary>
    /// <remarks>
    /// Only meaningful with <see cref="Default"/>. A caller who asks for an order chooses the
    /// direction, with a leading <c>-</c>.
    /// </remarks>
    public bool Descending { get; init; }

    /// <summary>
    /// The entity property this field is stored as, when it is not the property of the same name.
    /// </summary>
    /// <remarks>
    /// Write it with <c>nameof</c>, so that renaming the entity's property stops this compiling.
    /// </remarks>
    public string? MappedTo { get; init; }
}

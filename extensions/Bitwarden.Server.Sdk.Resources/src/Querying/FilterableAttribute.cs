namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Marks a field an expression may name: an advanced search, a bulk update or a bulk delete.
/// </summary>
/// <remarks>
/// <para>
/// An ordinary list operation takes discrete <c>filter[x]</c> parameters and needs nothing here. An expression
/// that names a field without this attribute is refused, so a resource with no filterable field cannot be
/// searched or changed in bulk.
/// </para>
/// <para>
/// As with <see cref="SortableAttribute"/>, a field is stored as the entity property of the same
/// name unless <see cref="MappedTo"/> says otherwise, and the first expression applied to the
/// resource checks that every filterable field resolves.
/// </para>
/// <para>
/// On the resource itself rather than on a property, the attribute names an inherited field,
/// such as <c>CreatedAt</c>.
/// </para>
/// </remarks>
/// <param name="field">
/// The inherited property this marks filterable. Only when the attribute is on the resource.
/// </param>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Class, AllowMultiple = true)]
public sealed class FilterableAttribute(string? field = null) : Attribute
{
    /// <summary>
    /// The inherited property this marks filterable, when on the resource.
    /// </summary>
    public string? Field { get; } = field;

    /// <summary>
    /// The entity property this field is stored as, when it is not the property of the same name.
    /// </summary>
    public string? MappedTo { get; init; }
}

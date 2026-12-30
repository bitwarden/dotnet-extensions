using System.Reflection;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// The <c>fields[type]</c> query parameter: a sparse fieldset, the attributes of a resource a caller
/// asked for.
/// </summary>
/// <typeparam name="T">The resource the fieldset is for; the parameter is named after its type.</typeparam>
/// <remarks>
/// <c>fields[account]=email,name</c> asks for those two attributes of each <c>account</c> and no others.
/// <c>default</c> is every attribute. <c>id</c> and <c>type</c> are always sent.
/// </remarks>
public readonly record struct Fields<T> where T : Resource
{
    /// <summary>
    /// A fieldset naming these attributes.
    /// </summary>
    /// <param name="names">The attributes, by the names a caller sends, in any case.</param>
    /// <exception cref="InvalidFieldsException">A name is not one of the resource's attributes.</exception>
    public Fields(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);

        var named = new HashSet<string>(StringComparer.Ordinal);

        foreach (var name in names)
        {
            named.Add(Attributes.FirstOrDefault(attribute => string.Equals(attribute, name, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidFieldsException(Parameter, name));
        }

        Names = named;
    }

    /// <summary>
    /// The query parameter it is read from: <c>fields[</c>, the resource's type, <c>]</c>.
    /// </summary>
    public static string Parameter { get; } = $"fields[{ResourceTypes.For(typeof(T))}]";

    /// <summary>
    /// The attributes a caller may name: every published attribute of the resource.
    /// </summary>
    public static IReadOnlySet<string> Attributes { get; } = typeof(T)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(property => property.Name is not (nameof(Resource.Id) or nameof(Resource.Type))
            && StoredFields.IsPublished(property))
        .Select(StoredFields.Published)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The attributes asked for, or null when the caller asked for every one.
    /// </summary>
    public IReadOnlySet<string>? Names { get; }

    /// <summary>
    /// Whether the response carries this attribute: true when no fieldset was sent.
    /// </summary>
    /// <param name="attribute">The attribute, by the name a caller sends.</param>
    public bool Includes(string attribute) => Names?.Contains(attribute) ?? true;

    /// <inheritdoc />
    public override string ToString() => Names is null ? string.Empty : string.Join(',', Names);

    /// <summary>
    /// Binds a handler's parameter.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="parameter">The handler's parameter.</param>
    /// <returns>The parameter.</returns>
    public static ValueTask<Fields<T>> BindAsync(HttpContext context, ParameterInfo parameter) =>
        ValueTask.FromResult((Fields<T>)FieldsBinding.Bind(typeof(Fields<T>), context.Request.Query));
}

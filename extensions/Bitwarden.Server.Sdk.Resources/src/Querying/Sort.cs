using System.Reflection;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// The order a caller asked a collection to be returned in, bound from <c>sort</c>.
/// </summary>
/// <remarks>
/// A comma-delimited list in order of precedence, a leading <c>-</c> meaning descending:
/// <c>sort=-createdAt,email</c>. The fields are those the resource marks <see cref="SortableAttribute"/>.
/// </remarks>
public sealed class Sort
{
    /// <summary>
    /// The query parameter a sort is read from.
    /// </summary>
    public const string Parameter = "sort";

    private Sort(IReadOnlyList<SortBy> fields) => Fields = fields;

    /// <summary>
    /// The fields to order by, in order of precedence.
    /// </summary>
    public IReadOnlyList<SortBy> Fields { get; }

    /// <summary>
    /// The resource whose fields these are, or null for a sort built with <see cref="By"/>, whose fields
    /// are the entity's own property names.
    /// </summary>
    internal Type? Resource { get; private init; }

    /// <summary>
    /// Builds a sort from fields.
    /// </summary>
    /// <remarks>
    /// Each field is the name of a property of the entity being sorted, not a resource's published name:
    /// <see cref="SortableAttribute.MappedTo"/> and a JSON name are not applied.
    /// </remarks>
    /// <param name="fields">The fields to order by, in order of precedence.</param>
    /// <exception cref="ArgumentException">No fields were given.</exception>
    public static Sort By(params SortBy[] fields)
    {
        ArgumentNullException.ThrowIfNull(fields);

        if (fields.Length == 0)
        {
            throw new ArgumentException("A sort must order by at least one field.", nameof(fields));
        }

        return new Sort(fields);
    }

    /// <summary>
    /// The order a resource is returned in when the caller does not ask for one.
    /// </summary>
    /// <typeparam name="T">The resource.</typeparam>
    /// <remarks>
    /// The field the resource marks <c>[Sortable(Default = true)]</c>.
    /// </remarks>
    /// <exception cref="InvalidOperationException">The resource declares no sortable fields.</exception>
    public static Sort Default<T>() where T : Resource => SortableFields.DefaultOf(typeof(T));

    /// <summary>
    /// Renders the sort the way a caller writes it: <c>-createdAt,email</c>.
    /// </summary>
    public override string ToString() => string.Join(',', Fields);

    /// <summary>
    /// Binds a handler's parameter.
    /// </summary>
    /// <param name="context">The request.</param>
    /// <param name="parameter">The handler's parameter.</param>
    /// <returns>The sort, or null when the caller chose none.</returns>
    public static ValueTask<Sort?> BindAsync(HttpContext context, ParameterInfo parameter) =>
        ValueTask.FromResult(SortBinding.Bind(
            context.Request.Query,
            parameter.Member is MethodInfo method ? SortableFields.ResourceOf(method.ReturnType) : null));

    /// <summary>
    /// A sort over a resource's fields.
    /// </summary>
    internal static Sort For(Type resource, IReadOnlyList<SortBy> fields) =>
        new(fields) { Resource = resource };
}

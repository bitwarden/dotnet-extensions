using System.Linq.Expressions;
using System.Reflection;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Applies a <see cref="Sort"/> to a query.
/// </summary>
public static class SortedQueryable
{
    /// <summary>
    /// Orders a query by the fields of a sort, in order of precedence.
    /// </summary>
    /// <typeparam name="TEntity">The row being ordered.</typeparam>
    /// <param name="source">The query to order.</param>
    /// <param name="sort">The order to apply.</param>
    /// <returns>The ordered query.</returns>
    /// <exception cref="InvalidOperationException">
    /// The row has no property matching one of the sort's fields.
    /// </exception>
    public static IOrderedQueryable<TEntity> SortedBy<TEntity>(this IQueryable<TEntity> source, Sort sort)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(sort);

        IOrderedQueryable<TEntity>? ordered = null;

        // Every sortable field is resolved, so one with no property fails the first sort, whichever it names.
        var stored = sort.Resource is { } resource ? StoredFields.SortableOn(resource, typeof(TEntity)) : null;

        foreach (var by in sort.Fields)
        {
            ordered = Then(source, ordered, by, Property<TEntity>(by, stored));
        }

        return ordered ?? throw new InvalidOperationException("A sort must order by at least one field.");
    }

    /// <summary>
    /// Orders a query by the fields of a sort, then by a field that breaks ties.
    /// </summary>
    /// <typeparam name="TEntity">The row being ordered.</typeparam>
    /// <typeparam name="TKey">What the tie is broken on.</typeparam>
    /// <param name="source">The query to order.</param>
    /// <param name="sort">The order to apply.</param>
    /// <param name="tieBreak">A field that is unique per row, such as its key.</param>
    /// <returns>The ordered query.</returns>
    public static IOrderedQueryable<TEntity> SortedBy<TEntity, TKey>(
        this IQueryable<TEntity> source,
        Sort sort,
        Expression<Func<TEntity, TKey>> tieBreak)
    {
        ArgumentNullException.ThrowIfNull(tieBreak);

        return source.SortedBy(sort).ThenBy(tieBreak);
    }

    private static PropertyInfo Property<TEntity>(SortBy by, IReadOnlyDictionary<string, PropertyInfo>? stored) =>
        StoredFields.Property(
            stored,
            typeof(TEntity),
            by.Field,
            () => $"'{by.Field}' is not a sortable field of the resource this sort was made for.",
            () => $"'{typeof(TEntity).Name}' has no property '{by.Field}' to sort by. A sort built by "
                + "hand names the entity's own properties.");

    private static IOrderedQueryable<TEntity> Then<TEntity>(
        IQueryable<TEntity> source,
        IOrderedQueryable<TEntity>? ordered,
        SortBy by,
        PropertyInfo property)
    {
        var parameter = Expression.Parameter(typeof(TEntity), "entity");

        var selector = Expression.Lambda(Expression.Property(parameter, property), parameter);

        var method = (ordered, by.IsDescending) switch
        {
            (null, false) => nameof(Queryable.OrderBy),
            (null, true) => nameof(Queryable.OrderByDescending),
            (_, false) => nameof(Queryable.ThenBy),
            (_, true) => nameof(Queryable.ThenByDescending),
        };

        var call = Expression.Call(
            typeof(Queryable),
            method,
            [typeof(TEntity), property.PropertyType],
            (ordered ?? source).Expression,
            Expression.Quote(selector));

        return (IOrderedQueryable<TEntity>)source.Provider.CreateQuery<TEntity>(call);
    }
}

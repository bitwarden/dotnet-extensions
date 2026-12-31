using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Pages a query by position: everything after the last row a caller saw, in the caller's order.
/// </summary>
/// <remarks>
/// A cursor records the sort it was issued under and is refused under any other. It does not record the filters.
/// A sort field that can be null is refused, because databases disagree about where nulls sort, and so is a
/// <see cref="float"/>, because MySQL does not match one against the value it returned.
/// </remarks>
public static class CursorQueryable
{
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerOptions.Web) { AllowDuplicateProperties = false };

    /// <summary>
    /// Narrows a query to what follows the cursor, orders it, and takes one more row than the page holds.
    /// </summary>
    /// <typeparam name="TEntity">The row being paged.</typeparam>
    /// <typeparam name="TKey">The tie-break's type.</typeparam>
    /// <param name="source">The query, already filtered.</param>
    /// <param name="page">The page asked for.</param>
    /// <param name="sort">The order to page in.</param>
    /// <param name="tieBreak">A unique, non-null field that orders rows sharing every sort value.</param>
    /// <returns>The query for the page and one row more.</returns>
    /// <exception cref="InvalidCursorException">The cursor is malformed, or was issued under a different sort.</exception>
    /// <exception cref="InvalidOperationException">
    /// A sort field or the tie-break can be null or is a <see cref="float"/>, the sort names a field its resource
    /// does not mark sortable or a property the entity does not have, or the page has a cursor and one of the
    /// fields cannot be compared.
    /// </exception>
    public static IQueryable<TEntity> Page<TEntity, TKey>(
        this IQueryable<TEntity> source,
        CursorPage page,
        Sort sort,
        Expression<Func<TEntity, TKey>> tieBreak)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(sort);
        ArgumentNullException.ThrowIfNull(tieBreak);

        var keys = Keys(sort, tieBreak);

        if (page.After is { } cursor)
        {
            source = source.Where(After<TEntity>(keys, tieBreak.Parameters[0], Decode(cursor, sort, keys)));
        }

        return source.SortedBy(sort, tieBreak).Take(page.Size + 1);
    }

    /// <summary>
    /// Keeps the page from what <see cref="Page"/> read, and issues the cursor for the next one.
    /// </summary>
    /// <typeparam name="TEntity">The row being paged.</typeparam>
    /// <typeparam name="TKey">The tie-break's type.</typeparam>
    /// <typeparam name="TResource">What the page publishes.</typeparam>
    /// <param name="rows">The rows <see cref="Page"/>'s query returned.</param>
    /// <param name="page">The page asked for.</param>
    /// <param name="sort">The order paged in: the same one given to <see cref="Page"/>.</param>
    /// <param name="tieBreak">The tie-break given to <see cref="Page"/>.</param>
    /// <param name="map">Turns a row into what the page publishes.</param>
    /// <returns>The page, with a cursor when more follow.</returns>
    /// <exception cref="InvalidOperationException">
    /// More rows follow, and a sort field or the tie-break can be null or is a <see cref="float"/>, or the sort
    /// names a field its resource does not mark sortable or a property the entity does not have.
    /// </exception>
    public static CursorPaged<TResource> ToCursorPage<TEntity, TKey, TResource>(
        this IReadOnlyList<TEntity> rows,
        CursorPage page,
        Sort sort,
        Expression<Func<TEntity, TKey>> tieBreak,
        Func<TEntity, TResource> map)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(sort);
        ArgumentNullException.ThrowIfNull(tieBreak);
        ArgumentNullException.ThrowIfNull(map);

        var kept = rows.Take(page.Size).ToList();
        var cursor = rows.Count > page.Size ? Encode(sort, Keys(sort, tieBreak), kept[^1]!) : null;

        return new CursorPaged<TResource>([.. kept.Select(map)], cursor);
    }

    /// <summary>
    /// One column of the order: how to read it from a row, and which way it runs.
    /// </summary>
    private sealed record Key(LambdaExpression Selector, Type Type, bool Descending)
    {
        public object? Read(object row) => Selector.Compile().DynamicInvoke(row);
    }

    private static List<Key> Keys<TEntity, TKey>(Sort sort, Expression<Func<TEntity, TKey>> tieBreak)
    {
        var keys = new List<Key>(sort.Fields.Count + 1);
        var row = tieBreak.Parameters[0];
        var stored = sort.Resource is { } resource ? StoredFields.SortableOn(resource, typeof(TEntity)) : null;

        foreach (var by in sort.Fields)
        {
            var property = StoredFields.Property(
                stored,
                typeof(TEntity),
                by.Field,
                () => $"'{by.Field}' is not a sortable field of the resource this sort was made for.",
                () => $"'{typeof(TEntity).Name}' has no property '{by.Field}' to page by. A sort built "
                    + "by hand names the entity's own properties.");

            RequirePageable(property, $"{typeof(TEntity).Name}.{property.Name}");

            keys.Add(new Key(
                Expression.Lambda(Expression.Property(row, property), row),
                property.PropertyType,
                by.IsDescending));
        }

        if (tieBreak.Body is MemberExpression { Member: PropertyInfo tieBreakProperty })
        {
            RequirePageable(tieBreakProperty, $"the tie-break of {typeof(TEntity).Name}");
        }
        else
        {
            RequirePageable(typeof(TKey), $"the tie-break of {typeof(TEntity).Name}");
        }

        // Ascending, as SortedBy applies it.
        keys.Add(new Key(tieBreak, typeof(TKey), Descending: false));

        return keys;
    }

    /// <summary>
    /// Refuses a property that can be null, including a reference type annotated as nullable, or that is a float.
    /// </summary>
    private static void RequirePageable(PropertyInfo property, string what)
    {
        if (!property.PropertyType.IsValueType
            && new NullabilityInfoContext().Create(property).ReadState == NullabilityState.Nullable)
        {
            throw CanBeNull(what);
        }

        RequirePageable(property.PropertyType, what);
    }

    private static void RequirePageable(Type type, string what)
    {
        if (Nullable.GetUnderlyingType(type) is not null)
        {
            throw CanBeNull(what);
        }

        if (type == typeof(float))
        {
            throw new InvalidOperationException(
                $"{what} is a float, and cannot be paged by cursor: MySQL does not match one against the value it "
                + "returned, so a page would repeat rows.");
        }
    }

    private static InvalidOperationException CanBeNull(string what) =>
        new($"{what} can be null, and cannot be paged by cursor: providers disagree about where "
            + "nulls sort, so the same cursor would mean different things on each.");

    /// <summary>
    /// The rows strictly after the cursor, in the order the keys describe.
    /// </summary>
    /// <remarks>
    /// The first key beyond the cursor's, or equal to it and the second beyond, and so on. Not a row-value
    /// comparison, which some databases lack and which cannot mix directions.
    /// </remarks>
    private static Expression<Func<TEntity, bool>> After<TEntity>(
        List<Key> keys,
        ParameterExpression row,
        object?[] values)
    {
        Expression? any = null;

        for (var keyIndex = 0; keyIndex < keys.Count; keyIndex++)
        {
            var key = keys[keyIndex];
            Expression all = Beyond(key.Selector.Body, CapturedValue.Of(values[keyIndex], key.Type), key.Descending);

            for (var earlierIndex = keyIndex - 1; earlierIndex >= 0; earlierIndex--)
            {
                var earlier = keys[earlierIndex];
                all = Expression.AndAlso(
                    Expression.Equal(earlier.Selector.Body, CapturedValue.Of(values[earlierIndex], earlier.Type)),
                    all);
            }

            any = any is null ? all : Expression.OrElse(any, all);
        }

        return Expression.Lambda<Func<TEntity, bool>>(any!, row);
    }

    /// <summary>
    /// A comparison by the type's operator, or by <c>CompareTo</c> where it has none, as a string does.
    /// </summary>
    private static Expression Beyond(Expression field, Expression value, bool descending)
    {
        if (field.Type.IsEnum)
        {
            var underlying = Enum.GetUnderlyingType(field.Type);
            field = Expression.Convert(field, underlying);
            value = Expression.Convert(value, underlying);
        }

        var comparison = descending ? ExpressionType.LessThan : ExpressionType.GreaterThan;

        try
        {
            return Expression.MakeBinary(comparison, field, value);
        }
        catch (InvalidOperationException)
        {
            var compare = field.Type.GetMethod(nameof(IComparable.CompareTo), [field.Type])
                ?? throw new InvalidOperationException($"{field.Type.Name} cannot be compared, so it cannot be paged by.");

            return Expression.MakeBinary(comparison, Expression.Call(field, compare, value), Expression.Constant(0));
        }
    }

    private static string Encode(Sort sort, List<Key> keys, object last)
    {
        var values = new JsonArray();

        foreach (var key in keys)
        {
            values.Add(JsonSerializer.SerializeToNode(key.Read(last), key.Type, JsonSerializerOptions.Web));
        }

        var json = new JsonObject { ["s"] = sort.ToString(), ["k"] = values }.ToJsonString();

        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
    }

    private static object?[] Decode(string cursor, Sort sort, List<Key> keys)
    {
        Issued? decoded;

        try
        {
            var base64 = cursor.Replace('-', '+').Replace('_', '/');
            base64 = base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');

            decoded = JsonSerializer.Deserialize<Issued>(Convert.FromBase64String(base64), Strict);
        }
        catch (Exception exception) when (exception is FormatException or JsonException)
        {
            throw new InvalidCursorException(cursor, "it was not issued by this operation.");
        }

        if (decoded?.Sort is not { } issuedFor)
        {
            throw new InvalidCursorException(cursor, "it was not issued by this operation.");
        }

        if (issuedFor != sort.ToString())
        {
            throw new InvalidCursorException(
                cursor,
                "it was issued for a different sort. A cursor continues the order it was issued in.");
        }

        if (decoded.Keys is not { } values || values.Length != keys.Count)
        {
            throw new InvalidCursorException(cursor, "it was not issued by this operation.");
        }

        var typed = new object?[keys.Count];

        for (var keyIndex = 0; keyIndex < keys.Count; keyIndex++)
        {
            try
            {
                typed[keyIndex] = Read(values[keyIndex], keys[keyIndex].Type)
                    ?? throw new InvalidCursorException(cursor, "it was not issued by this operation.");
            }
            // NotSupportedException: the key's type has no converter.
            catch (Exception exception) when (exception is JsonException or NotSupportedException)
            {
                throw new InvalidCursorException(cursor, "it was not issued by this operation.");
            }
        }

        return typed;
    }

    /// <summary>
    /// One key's value, or null where some database cannot hold it.
    /// </summary>
    private static object? Read(JsonElement written, Type type)
    {
        if (type == typeof(DateTimeOffset))
        {
            return QueryableQuery.Instant(written);
        }

        return written.Deserialize(type, JsonSerializerOptions.Web) switch
        {
            // PostgreSQL refuses a parameter in local time.
            DateTime { Kind: DateTimeKind.Local } date => date.ToUniversalTime(),

            // PostgreSQL cannot store a NUL, and fails the query that sends one.
            string text when text.Contains('\0') => null,
            '\0' => null,

            // SQL Server and MySQL cannot store infinity, and 1e999 reads as it.
            double number when !double.IsFinite(number) => null,
            var value => value,
        };
    }

    /// <summary>
    /// A cursor as <see cref="Encode"/> writes it: the sort it was issued under, and the last row's keys.
    /// </summary>
    private sealed class Issued
    {
        [JsonPropertyName("s")]
        public string? Sort { get; init; }

        [JsonPropertyName("k")]
        public JsonElement[]? Keys { get; init; }
    }
}

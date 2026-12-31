using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Turns a <see cref="Query"/> into a predicate a database can run.
/// </summary>
public static class QueryableQuery
{
    /// <summary>
    /// Narrows a query to the rows an expression matches.
    /// </summary>
    /// <typeparam name="TEntity">The row being filtered.</typeparam>
    /// <param name="source">The query to narrow.</param>
    /// <param name="query">The expression to apply.</param>
    /// <returns>The narrowed query.</returns>
    /// <exception cref="InvalidOperationException">
    /// The row has no property matching a field the expression names, or the expression was read from a
    /// request and never checked against its resource.
    /// </exception>
    /// <exception cref="InvalidRequestException">
    /// The expression compares a field in a way its type does not allow: orders one that has no
    /// order, asks for null where it cannot be null, looks for a substring in something other than
    /// text, or looks for one with the field written before the text.
    /// </exception>
    public static IQueryable<TEntity> Matching<TEntity>(this IQueryable<TEntity> source, Query query)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(query);

        // Refused rather than matched by the entity's own property names, which would let a
        // caller filter on, and probe with 'in', columns the resource never publishes.
        if (query is { ReadFromText: true, Resource: null })
        {
            throw new InvalidOperationException(
                "This expression was read from a request but never checked against the fields its "
                + "resource marks filterable. Take it as a Search<T> on a [StandardSearch] operation, or as "
                + "a bulk request on a [StandardBulkUpdate], [StandardBulkDelete] or [StandardBulkAction] one.");
        }

        var parameter = Expression.Parameter(typeof(TEntity), "row");

        // Every filterable field is resolved, so one with no property fails the first filter, whichever it names.
        var stored = query.Resource is { } resource ? StoredFields.FilterableOn(resource, typeof(TEntity)) : null;
        var row = new Row(parameter, stored);

        return source.Where(Expression.Lambda<Func<TEntity, bool>>(Predicate(query.Root, row), parameter));
    }

    /// <summary>
    /// A date in UTC, read as UTC when it has no offset.
    /// </summary>
    internal static DateTimeOffset Instant(JsonElement literal)
    {
        var written = literal.Deserialize<DateTime>(JsonSerializerOptions.Web);

        return written.Kind == DateTimeKind.Unspecified
            ? new DateTimeOffset(written, TimeSpan.Zero)
            : literal.Deserialize<DateTimeOffset>(JsonSerializerOptions.Web).ToUniversalTime();
    }

    private static Expression Predicate(QueryTerm term, Row row) => term.Operator switch
    {
        QueryOperator.And => Combine(term, row, Expression.AndAlso),
        QueryOperator.Or => Combine(term, row, Expression.OrElse),
        QueryOperator.Not => Expression.Not(Predicate(Single(term), row)),
        QueryOperator.Equal => Compare(term, row, Expression.Equal),
        QueryOperator.NotEqual => Compare(term, row, Expression.NotEqual),
        QueryOperator.GreaterThan => Compare(term, row, Expression.GreaterThan),
        QueryOperator.GreaterThanOrEqual => Compare(term, row, Expression.GreaterThanOrEqual),
        QueryOperator.LessThan => Compare(term, row, Expression.LessThan),
        QueryOperator.LessThanOrEqual => Compare(term, row, Expression.LessThanOrEqual),
        QueryOperator.In => Contains(term, row),
        _ => throw new InvalidOperationException(
            $"'{term.Operator}' is not something a query can be narrowed by on its own."),
    };

    private static Expression Combine(
        QueryTerm term,
        Row row,
        Func<Expression, Expression, Expression> join)
    {
        if (term.Terms.Count < 2)
        {
            throw new InvalidRequestException(
                $"'{Written(term.Operator)}' combines two or more terms, and was given {term.Terms.Count}.",
                "/filter");
        }

        return Balanced([.. term.Terms.Select(each => Predicate(each, row))], join);
    }

    /// <summary>
    /// The terms joined as a balanced tree.
    /// </summary>
    /// <remarks>
    /// Query providers walk an expression recursively, and a left fold is as deep as its number of terms.
    /// </remarks>
    private static Expression Balanced(ReadOnlySpan<Expression> terms, Func<Expression, Expression, Expression> join) =>
        terms.Length == 1
            ? terms[0]
            : join(Balanced(terms[..(terms.Length / 2)], join), Balanced(terms[(terms.Length / 2)..], join));

    private static QueryTerm Single(QueryTerm term) =>
        term.Terms.Count == 1
            ? term.Terms[0]
            : throw new InvalidRequestException(
                $"'!' negates exactly one term, and was given {term.Terms.Count}.", "/filter");

    private static Expression Compare(
        QueryTerm term,
        Row row,
        Func<Expression, Expression, Expression> compare)
    {
        var (field, literal, literalFirst) = Pair(term, row);
        var value = CapturedValue.Of(Convert(literal, field.Type), field.Type);

        try
        {
            // In the order written, so '5 < count' is the rows whose count is above 5.
            return literalFirst ? compare(value, field) : compare(field, value);
        }
        catch (InvalidOperationException)
        {
            // Only an ordering can fail here: every type has an equality, and text, a bool or an
            // enumeration has no order a filter could mean.
            throw new InvalidRequestException(
                $"'{term.Terms.First(each => each.Operator == QueryOperator.Var).Field}' cannot be ordered, so "
                + "it can be compared only with '==', '!=' or 'in'.",
                "/filter");
        }
    }

    /// <summary>
    /// Membership when the literal is an array, or a substring match when it is a string.
    /// </summary>
    private static Expression Contains(QueryTerm term, Row row)
    {
        var (field, literal, literalFirst) = Pair(term, row);

        if (literal.ValueKind == JsonValueKind.Array)
        {
            // Of the field's own type, so a field that can be null can be asked for null.
            var values = literal.EnumerateArray()
                .Select(value => Convert(value, field.Type))
                .ToArray();

            var typed = Array.CreateInstance(field.Type, values.Length);
            Array.Copy(values, typed, values.Length);

            return Expression.Call(
                typeof(Enumerable),
                nameof(Enumerable.Contains),
                [field.Type],
                CapturedValue.Of(typed, typed.GetType()),
                field);
        }

        if (field.Type != typeof(string) || literal.ValueKind != JsonValueKind.String)
        {
            throw new InvalidRequestException(
                "'in' looks for text in a text field, or for a field's value in a list.", "/filter");
        }

        if (!literalFirst)
        {
            throw new InvalidRequestException(
                "'in' takes the text to look for first, then the field: { \"in\": [\"text\", { \"var\": \"field\" }] }.",
                "/filter");
        }

        return Expression.Call(
            field,
            typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!,
            CapturedValue.Of(Convert(literal, typeof(string)), typeof(string)));
    }

    /// <summary>
    /// The one field and one literal a comparison is between.
    /// </summary>
    private static (MemberExpression Field, JsonElement Literal, bool LiteralFirst) Pair(
        QueryTerm term,
        Row row)
    {
        if (term.Terms.Count != 2)
        {
            throw new InvalidRequestException(
                $"'{Written(term.Operator)}' compares exactly two operands, and was given {term.Terms.Count}.",
                "/filter");
        }

        var named = term.Terms.Where(each => each.Operator == QueryOperator.Var).ToArray();
        var literals = term.Terms.Where(each => each.Value is not null).ToArray();

        if (named.Length != 1 || literals.Length != 1)
        {
            throw new InvalidRequestException(
                "A comparison must be between one field and one value.", "/filter");
        }

        return (Member(row, named[0].Field!), literals[0].Value!.Value, term.Terms[0].Value is not null);
    }

    private static MemberExpression Member(Row row, string field)
    {
        var property = StoredFields.Property(
            row.Stored,
            row.Parameter.Type,
            field,
            () => $"'{field}' is not a filterable field of the resource this query was validated for.",
            () => $"{row.Parameter.Type.Name} has no property '{field}' to filter on. A query built by "
                + "hand names the entity's own properties.");

        return Expression.Property(row.Parameter, property);
    }

    private static string Written(QueryOperator? @operator) =>
        Query.Operators.First(spelling => spelling.Value == @operator).Key;

    private static Type Underlying(Type type) => Nullable.GetUnderlyingType(type) ?? type;

    private static object? Convert(JsonElement literal, Type type)
    {
        var target = Underlying(type);

        if (literal.ValueKind is JsonValueKind.Null)
        {
            return !type.IsValueType || Nullable.GetUnderlyingType(type) is not null
                ? null
                : throw new InvalidRequestException(
                    "null is not a value this field can hold, so nothing can be compared against it.", "/filter");
        }

        if (target.IsEnum)
        {
            return literal.ValueKind == JsonValueKind.String
                   && EnumValues.TryParse(target, (string)Read(literal, typeof(string))!, out var member)
                ? member
                : throw CannotHold();
        }

        return Read(literal, target);
    }

    private static object? Read(JsonElement literal, Type target)
    {
        // JsonElement.GetString throws InvalidOperationException for half a surrogate pair.
        try
        {
            if (target == typeof(DateTimeOffset))
            {
                return Instant(literal);
            }

            if (target == typeof(DateTime))
            {
                return Instant(literal).UtcDateTime;
            }

            var value = literal.Deserialize(target, JsonSerializerOptions.Web);

            // PostgreSQL cannot store a NUL, and fails the query that sends one.
            return value is string text && text.Contains('\0') ? throw CannotHold() : value;
        }
        // JsonException for a literal the field's type cannot hold, NotSupportedException for a
        // field whose type has no converter: either way, nothing a filter can compare it against.
        catch (Exception exception) when (exception is JsonException or NotSupportedException)
        {
            throw CannotHold();
        }
    }

    private static InvalidRequestException CannotHold() =>
        new("The filter compares a field against a value the field cannot hold.", "/filter");

    /// <summary>
    /// The row being filtered, and where each field it may be filtered by is stored.
    /// </summary>
    private sealed record Row(ParameterExpression Parameter, IReadOnlyDictionary<string, PropertyInfo>? Stored);
}

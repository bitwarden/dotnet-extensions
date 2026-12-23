using System.ComponentModel;
using System.Globalization;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Reads a <c>Filter&lt;T&gt;</c> from the query parameter named after it, for its
/// <c>BindAsync</c>.
/// </summary>
internal static class FilterBinding
{
    /// <summary>
    /// The filter the query asks for, or null when it asks for none.
    /// </summary>
    /// <param name="modelType">The parameter's type, a <c>Filter&lt;T&gt;</c>.</param>
    /// <param name="name">The parameter's name: <c>id</c> reads <c>filter[id]</c>.</param>
    /// <param name="query">The request's query string.</param>
    /// <returns>The filter, or null when the parameter is absent.</returns>
    /// <exception cref="InvalidFilterException">The value cannot be read as the filter.</exception>
    public static object? Bind(Type modelType, string name, IQueryCollection query)
    {
        var parameter = $"filter[{name}]";
        var shape = FilterShape.Of(modelType)
            ?? throw new InvalidOperationException(
                $"'{name}' is bound as a filter but is not a Filter<T>.");

        var supplied = query[parameter];

        if (supplied.Count == 0)
        {
            return null;
        }

        if (shape.Range)
        {
            return Range(shape, Single(supplied, parameter), parameter);
        }

        if (!shape.Many)
        {
            // A single value is taken whole: a comma in it is part of the value.
            return One(shape, Single(supplied, parameter).Trim(), parameter);
        }

        // The standards require both repeated parameters and comma-delimited lists, in any combination.
        var raw = new List<string>();

        foreach (var value in supplied)
        {
            if (!FilterSyntax.TrySplit(value ?? string.Empty, out var parts))
            {
                throw InvalidFilterException.Because(
                    parameter,
                    $"'{parameter}' ends in a backslash that escapes nothing: '{value}'. A backslash in a value is written \\\\.");
            }

            raw.AddRange(parts.Where(part => part.Length > 0));
        }

        return Many(shape, modelType.GetGenericArguments()[0], [.. raw]);
    }

    private static string Single(Microsoft.Extensions.Primitives.StringValues supplied, string parameter) =>
        supplied.Count == 1
            ? supplied[0] ?? string.Empty
            : throw new InvalidFilterException(parameter, string.Join(',', supplied!), "accepts one value");

    private static object Range(FilterShape shape, string raw, string parameter)
    {
        var expected = $"expects a range such as [begin,end), with {Describe(shape.Element)} bounds or * for no limit";

        if (!FilterSyntax.TryRange(raw, out var bounds))
        {
            throw new InvalidFilterException(parameter, raw, expected);
        }

        object? lower = null;
        object? upper = null;

        if ((bounds.Lower is { } from && !TryConvert(shape.Element, from, out lower))
            || (bounds.Upper is { } to && !TryConvert(shape.Element, to, out upper)))
        {
            throw new InvalidFilterException(parameter, raw, expected);
        }

        try
        {
            return Activator.CreateInstance(
                typeof(Filter<>).MakeGenericType(typeof(Range<>).MakeGenericType(shape.Element)),
                Activator.CreateInstance(
                    typeof(Range<>).MakeGenericType(shape.Element),
                    lower,
                    bounds.LowerInclusive,
                    upper,
                    bounds.UpperInclusive))!;
        }
        catch (System.Reflection.TargetInvocationException invalid) when (invalid.InnerException is ArgumentException reason)
        {
            throw InvalidFilterException.Because(
                parameter,
                $"'{parameter}' is '{raw}', which describes no values: {reason.Message}");
        }
    }

    /// <remarks>
    /// Values that will not parse are dropped, as the standards have identifiers that name nothing absent from
    /// the result rather than reported.
    /// </remarks>
    private static object Many(FilterShape shape, Type declared, string[] raw)
    {
        var list = (System.Collections.IList)Activator.CreateInstance(
            typeof(List<>).MakeGenericType(shape.Element))!;

        foreach (var value in raw)
        {
            if (TryConvert(shape.Element, value, out var converted))
            {
                list.Add(converted);
            }
        }

        object values = list;

        if (declared.IsArray)
        {
            var array = Array.CreateInstance(shape.Element, list.Count);
            list.CopyTo(array, 0);
            values = array;
        }

        return Activator.CreateInstance(typeof(Filter<>).MakeGenericType(declared), values)!;
    }

    private static object One(FilterShape shape, string raw, string parameter)
    {
        if (!TryConvert(shape.Element, raw, out var converted))
        {
            // A comma here most likely means two values sent to a filter that takes one.
            throw raw.Contains(',', StringComparison.Ordinal)
                ? new InvalidFilterException(parameter, raw, "accepts one value")
                : new InvalidFilterException(parameter, raw, $"expects {WithArticle(Describe(shape.Element))}");
        }

        return Activator.CreateInstance(typeof(Filter<>).MakeGenericType(shape.Element), converted)!;
    }

    private static bool TryConvert(Type target, string value, out object? converted)
    {
        converted = null;

        // An enumeration travels as its published name, which is not its CLR name.
        if (target.IsEnum)
        {
            return EnumValues.TryParse(target, value, out converted);
        }

        // PostgreSQL cannot store a NUL, and fails the query that sends one.
        if (value.Contains('\0'))
        {
            return false;
        }

        // The date converters read empty text as the first day of year 1.
        if (value.Length == 0 && target.IsValueType)
        {
            return false;
        }

        // The converter below moves an instant written in UTC into the host's local time.
        if (target == typeof(DateTime))
        {
            var read = DateTime.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var instant);
            converted = instant;

            return read;
        }

        // The converter below gives a value without an offset the host's own.
        if (target == typeof(DateTimeOffset))
        {
            var read = DateTimeOffset.TryParse(
                value,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var instant);
            converted = instant;

            return read;
        }

        try
        {
            converted = TypeDescriptor.GetConverter(target)
                .ConvertFromString(null, CultureInfo.InvariantCulture, value);

            return converted is not null;
        }
        catch (Exception exception) when (
            exception is FormatException or NotSupportedException or ArgumentException or OverflowException)
        {
            return false;
        }
    }

    private static string Describe(Type type) => type == typeof(Guid) ? "identifier" : type.Name.ToLowerInvariant();

    /// <summary>
    /// The noun after "a" or "an".
    /// </summary>
    internal static string WithArticle(string described) =>
        ("aeiou".Contains(described[0], StringComparison.Ordinal) ? "an " : "a ") + described;
}

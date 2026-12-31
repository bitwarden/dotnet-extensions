namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A range a caller filtered by, bound from <c>filter[…]=[begin,end)</c>.
/// </summary>
/// <typeparam name="T">What the range spans: a date, a number.</typeparam>
/// <remarks>
/// <c>[</c> and <c>]</c> include the bound, <c>(</c> and <c>)</c> exclude it, and <c>*</c> leaves
/// that end open: <c>[3,*)</c> is three or more.
/// </remarks>
public sealed record Range<T> where T : struct, IComparable<T>
{
    /// <summary>
    /// Describes a range.
    /// </summary>
    /// <param name="lower">The lower bound, or null for none.</param>
    /// <param name="lowerInclusive">Whether the lower bound is in the range.</param>
    /// <param name="upper">The upper bound, or null for none.</param>
    /// <param name="upperInclusive">Whether the upper bound is in the range.</param>
    /// <exception cref="ArgumentException">The range is inverted, or cannot contain anything.</exception>
    public Range(T? lower, bool lowerInclusive, T? upper, bool upperInclusive)
    {
        if (lower is { } from && upper is { } to)
        {
            var order = from.CompareTo(to);

            if (order > 0)
            {
                throw new ArgumentException("The lower bound is above the upper bound.");
            }

            if (order == 0 && !(lowerInclusive && upperInclusive))
            {
                throw new ArgumentException("The bounds are equal and one excludes itself, so nothing is in range.");
            }
        }

        Lower = lower;
        Upper = upper;
        LowerInclusive = lower is not null && lowerInclusive;
        UpperInclusive = upper is not null && upperInclusive;
    }

    /// <summary>
    /// The lower bound, or null when the range is open below.
    /// </summary>
    public T? Lower { get; }

    /// <summary>
    /// The upper bound, or null when the range is open above.
    /// </summary>
    public T? Upper { get; }

    /// <summary>
    /// Whether the lower bound itself is in the range.
    /// </summary>
    public bool LowerInclusive { get; }

    /// <summary>
    /// Whether the upper bound itself is in the range.
    /// </summary>
    public bool UpperInclusive { get; }

    /// <summary>
    /// Whether a value falls within the range.
    /// </summary>
    /// <param name="value">The value.</param>
    public bool Contains(T value) =>
        (Lower is not { } lower || (LowerInclusive ? value.CompareTo(lower) >= 0 : value.CompareTo(lower) > 0))
        && (Upper is not { } upper || (UpperInclusive ? value.CompareTo(upper) <= 0 : value.CompareTo(upper) < 0));
}

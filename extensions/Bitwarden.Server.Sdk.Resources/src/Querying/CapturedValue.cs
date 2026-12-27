using System.Linq.Expressions;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A value placed in an expression tree through a closure, which a query provider sends as a parameter.
/// </summary>
internal static class CapturedValue
{
    /// <summary>
    /// An expression reading a value through a closure.
    /// </summary>
    /// <param name="value">The value, which must be assignable to <paramref name="type"/>.</param>
    /// <param name="type">The type the expression has.</param>
    /// <returns>A member access on a captured holder of the value.</returns>
    public static MemberExpression Of(object? value, Type type)
    {
        var holder = Activator.CreateInstance(typeof(Holder<>).MakeGenericType(type), value)!;

        return Expression.Property(Expression.Constant(holder), nameof(Holder<int>.Value));
    }

    private sealed class Holder<T>(T value)
    {
        public T Value { get; } = value;
    }
}

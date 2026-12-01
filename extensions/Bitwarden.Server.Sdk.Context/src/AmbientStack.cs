using System.Collections.Immutable;

namespace Bitwarden.Server.Sdk.Context;

/// <summary>
/// A value that flows on the execution context as a stack of disposable entries: the innermost entry is current, and
/// disposing it restores the one it was pushed inside.
/// </summary>
/// <remarks>
/// <para>
/// The execution context carries a reference to the entry, so a flow forked inside an entry, such as a task started
/// and not awaited, shares it with its parent. Disposing an entry therefore touches the ambient value only on the flow
/// where that entry is current: a forked flow keeps the value it started with after its parent's entry ends.
/// </para>
/// <para>
/// Disposing entries out of order never brings back one already disposed. An entry disposed while an entry pushed
/// inside it is still current is passed over when that inner entry restores, on the flow that disposed it, so disposing
/// an outer entry and then the inner one leaves none of them current. Another flow holding the same entry is not moved. An entry disposed while it was current is not passed over: a forked flow
/// that pushes and disposes an entry of its own returns to the value it started with.
/// </para>
/// </remarks>
/// <typeparam name="T">The value each entry holds.</typeparam>
internal sealed class AmbientStack<T>
{
    private readonly AsyncLocal<Entry?> _ambient = new();

    // The entries this flow disposed while an entry pushed inside them was current. Kept per flow, not on the entry:
    // forked flows share the entry, and one flow disposing it must not move another.
    private readonly AsyncLocal<ImmutableHashSet<Entry>?> _disposedOutOfOrder = new();

    /// <summary>
    /// The innermost entry's value on this flow, or the default when there is none.
    /// </summary>
    public T? Current => _ambient.Value is { } entry ? entry.Value : default;

    /// <summary>
    /// Makes <paramref name="value"/> current until the returned value is disposed.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>Restores whatever was current before, when disposed.</returns>
    public IDisposable Push(T value)
    {
        var entry = new Entry(this, value, _ambient.Value);
        _ambient.Value = entry;

        return entry;
    }

    private sealed class Entry(AmbientStack<T> stack, T value, Entry? outer) : IDisposable
    {
        public T Value { get; } = value;

        public Entry? Outer { get; } = outer;

        public void Dispose()
        {
            // Only the flow disposing it moves, so whichever flow disposes it first, every other flow holding it still
            // restores on its own dispose. An inner entry still current here stays current until it is disposed itself.
            var current = stack._ambient.Value;
            if (!ReferenceEquals(current, this))
            {
                if (Encloses(current))
                {
                    stack._disposedOutOfOrder.Value = (stack._disposedOutOfOrder.Value ?? []).Add(this);
                }

                // Otherwise this flow has disposed it already.
                return;
            }

            var restored = Outer;

            if (stack._disposedOutOfOrder.Value is { } passedOver)
            {
                while (restored is not null && passedOver.Contains(restored))
                {
                    passedOver = passedOver.Remove(restored);
                    restored = restored.Outer;
                }

                stack._disposedOutOfOrder.Value = passedOver.IsEmpty ? null : passedOver;
            }

            stack._ambient.Value = restored;
        }

        private bool Encloses(Entry? entry)
        {
            for (var outer = entry?.Outer; outer is not null; outer = outer.Outer)
            {
                if (ReferenceEquals(outer, this))
                {
                    return true;
                }
            }

            return false;
        }
    }
}

namespace Bitwarden.Server.Sdk.Context.Tests;

/// <summary>
/// The stack <see cref="ContextScope"/> and <see cref="CallChain"/> keep their current value in.
/// </summary>
public sealed class AmbientStackTests
{
    [Fact]
    public void Push_Nested_RestoresTheOuterEntry()
    {
        var stack = new AmbientStack<string>();

        using (stack.Push("outer"))
        {
            using (stack.Push("inner"))
            {
                Assert.Equal("inner", stack.Current);
            }

            Assert.Equal("outer", stack.Current);
        }

        Assert.Null(stack.Current);
    }

    // Disposing the outer entry first leaves the inner one current until it is disposed too, and then neither is.
    [Fact]
    public void Dispose_OutOfOrder_DoesNotBringBackADisposedEntry()
    {
        var stack = new AmbientStack<string>();
        var outer = stack.Push("outer");
        var inner = stack.Push("inner");

        outer.Dispose();
        Assert.Equal("inner", stack.Current);

        inner.Dispose();
        Assert.Null(stack.Current);
    }

    // Restoring walks past every disposed entry, however many, to the nearest one still open.
    [Fact]
    public void Dispose_OutOfOrder_RestoresTheNearestOpenEntry()
    {
        var stack = new AmbientStack<string>();

        using (stack.Push("open"))
        {
            var first = stack.Push("first");
            var second = stack.Push("second");
            var third = stack.Push("third");

            first.Dispose();
            second.Dispose();
            third.Dispose();

            Assert.Equal("open", stack.Current);
        }
    }

    [Fact]
    public async Task Push_WorkStartedInside_KeepsTheValueAfterTheEntryIsDisposed()
    {
        var stack = new AmbientStack<string>();
        var disposed = new TaskCompletionSource();
        Task<string?> child;

        using (stack.Push("parent"))
        {
            child = Task.Run(async () =>
            {
                await disposed.Task;
                return stack.Current;
            }, TestContext.Current.CancellationToken);
        }

        Assert.Null(stack.Current);
        disposed.SetResult();

        Assert.Equal("parent", await child);
    }

    // Whichever flow disposes an entry first, the flow that pushed it still restores what came before.
    [Fact]
    public async Task Dispose_OnAForkedFlowFirst_StillRestoresTheFlowThatPushedIt()
    {
        var stack = new AmbientStack<string>();

        using (stack.Push("outer"))
        {
            var entry = stack.Push("inner");

            await Task.Run(entry.Dispose, TestContext.Current.CancellationToken);
            Assert.Equal("inner", stack.Current);

            entry.Dispose();
            Assert.Equal("outer", stack.Current);
        }

        Assert.Null(stack.Current);
    }

    [Fact]
    public void Dispose_Twice_RestoresOnce()
    {
        var stack = new AmbientStack<string>();

        using (stack.Push("outer"))
        {
            var entry = stack.Push("inner");
            entry.Dispose();
            entry.Dispose();

            Assert.Equal("outer", stack.Current);
        }
    }

    // A forked flow that pushes and disposes an entry of its own returns to the value it started with, even after the
    // parent disposed that value's entry.
    [Fact]
    public async Task Push_WorkStartedInside_ReturnsToTheValueItStartedWithAfterAnEntryOfItsOwn()
    {
        var stack = new AmbientStack<string>();
        var disposed = new TaskCompletionSource();
        Task<(string? Inside, string? After)> child;

        using (stack.Push("parent"))
        {
            child = Task.Run(async () =>
            {
                await disposed.Task;

                string? inside;
                using (stack.Push("own"))
                {
                    inside = stack.Current;
                }

                return (inside, stack.Current);
            }, TestContext.Current.CancellationToken);
        }

        disposed.SetResult();

        Assert.Equal(("own", "parent"), await child);
    }

    // One flow disposing an entry out of order doesn't move another flow holding the same entry: a forked flow still
    // returns to the value it started with.
    [Fact]
    public async Task Dispose_OutOfOrderOnTheParent_AForkedFlowStillReturnsToTheValueItStartedWith()
    {
        var stack = new AmbientStack<string>();
        var disposed = new TaskCompletionSource();
        Task<(string? Before, string? After)> child;

        using (stack.Push("enclosing"))
        {
            var started = stack.Push("started");

            child = Task.Run(async () =>
            {
                await disposed.Task;

                var before = stack.Current;
                using (stack.Push("own"))
                {
                }

                return (before, stack.Current);
            }, TestContext.Current.CancellationToken);

            var inner = stack.Push("inner");
            started.Dispose();
            inner.Dispose();
            disposed.SetResult();

            Assert.Equal(("started", "started"), await child);
        }
    }

    // A forked flow disposing its parent's entry out of order doesn't move the parent off that entry.
    [Fact]
    public async Task Dispose_OutOfOrderOnAForkedFlow_TheParentStillReturnsToItsEntry()
    {
        var stack = new AmbientStack<string>();

        using (stack.Push("enclosing"))
        {
            using var mine = stack.Push("mine");

            await Task.Run(() =>
            {
                var own = stack.Push("own");
                mine.Dispose();
                own.Dispose();
            }, TestContext.Current.CancellationToken);

            using (stack.Push("another"))
            {
            }

            Assert.Equal("mine", stack.Current);
        }
    }
}

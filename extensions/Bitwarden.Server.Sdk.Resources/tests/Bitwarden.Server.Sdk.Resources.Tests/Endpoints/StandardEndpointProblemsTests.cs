
using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Endpoints;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// Problems found while endpoints are built are reported once each, in the order found, however
/// many times the framework builds an endpoint and from however many threads.
/// </summary>
public sealed class StandardEndpointProblemsTests
{
    private static readonly MethodInfo Handler = typeof(StandardEndpointProblemsTests).GetMethod(nameof(Of_Nothing_Empty))!;
    private static readonly IReadOnlySet<MethodInfo> Mine = new HashSet<MethodInfo> { Handler };
    private static readonly MethodInfo Other = typeof(StandardEndpointProblemsTests).GetMethod(nameof(Of_IsASnapshot))!;

    [Fact]
    public void Of_Nothing_Empty()
    {
        Assert.Empty(new StandardEndpointProblems().Of(Mine));
    }

    [Fact]
    public void Of_SameProblemTwice_OnceInTheOrderFound()
    {
        var problems = new StandardEndpointProblems();

        problems.Add(Handler, "second");
        problems.Add(Handler, "first");
        problems.Add(Handler, "second");

        Assert.Equal(["second", "first"], problems.Of(Mine));
    }

    // Ordinal, so problems differing only in case are both reported.
    [Fact]
    public void Of_DifferingInCase_Both()
    {
        var problems = new StandardEndpointProblems();

        problems.Add(Handler, "Problem");
        problems.Add(Handler, "problem");

        Assert.Equal(2, problems.Of(Mine).Count);
    }

    [Fact]
    public void Of_IsASnapshot()
    {
        var problems = new StandardEndpointProblems();
        problems.Add(Handler, "one");

        var snapshot = problems.Of(Mine);
        problems.Add(Handler, "two");

        Assert.Equal(["one"], snapshot);
    }

    [Fact]
    public async Task Add_FromManyThreads_EachOnce()
    {
        var problems = new StandardEndpointProblems();

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(
            () =>
            {
                for (var i = 0; i < 200; i++)
                {
                    problems.Add(Handler, $"problem {i}");
                }
            },
            TestContext.Current.CancellationToken)));

        Assert.Equal(200, problems.Of(Mine).Count);
        Assert.Equal(200, problems.Of(Mine).Distinct().Count());
    }

    // Route builders that share a service provider share the problems: each check asks only for its own handlers'.
    [Fact]
    public void Of_OnlyTheNamedHandlersProblems()
    {
        var problems = new StandardEndpointProblems();
        problems.Add(Handler, "mine");
        problems.Add(Other, "theirs");

        Assert.Equal(["mine"], problems.Of(new HashSet<MethodInfo> { Handler }));
        Assert.Equal(["theirs"], problems.Of(new HashSet<MethodInfo> { Other }));
        Assert.Equal(["mine", "theirs"], problems.Of(new HashSet<MethodInfo> { Handler, Other }));
    }

    // One problem found on two handlers, as when a shared rule refuses both, is reported once.
    [Fact]
    public void Of_SameProblemOnTwoHandlers_Once()
    {
        var problems = new StandardEndpointProblems();
        problems.Add(Handler, "shared");
        problems.Add(Other, "shared");

        Assert.Equal(["shared"], problems.Of(new HashSet<MethodInfo> { Handler, Other }));
    }
}

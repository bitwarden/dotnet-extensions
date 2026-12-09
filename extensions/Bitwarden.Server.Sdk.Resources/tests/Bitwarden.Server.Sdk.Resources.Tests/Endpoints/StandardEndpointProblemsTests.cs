
using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Endpoints;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// Problems found while endpoints are built are reported once each, in the order found, however
/// many times the framework builds an endpoint and from however many threads.
/// </summary>
public sealed class StandardEndpointProblemsTests
{
    private static readonly MethodInfo Handler = typeof(StandardEndpointProblemsTests).GetMethod(nameof(All_Nothing_Empty))!;
    private static readonly MethodInfo Other = typeof(StandardEndpointProblemsTests).GetMethod(nameof(All_IsASnapshot))!;

    [Fact]
    public void All_Nothing_Empty()
    {
        Assert.Empty(new StandardEndpointProblems().All);
    }

    [Fact]
    public void All_SameProblemTwice_OnceInTheOrderFound()
    {
        var problems = new StandardEndpointProblems();

        problems.Add(Handler, "second");
        problems.Add(Handler, "first");
        problems.Add(Handler, "second");

        Assert.Equal(["second", "first"], problems.All);
    }

    // Ordinal, so problems differing only in case are both reported.
    [Fact]
    public void All_DifferingInCase_Both()
    {
        var problems = new StandardEndpointProblems();

        problems.Add(Handler, "Problem");
        problems.Add(Handler, "problem");

        Assert.Equal(2, problems.All.Count);
    }

    [Fact]
    public void All_IsASnapshot()
    {
        var problems = new StandardEndpointProblems();
        problems.Add(Handler, "one");

        var snapshot = problems.All;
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

        Assert.Equal(200, problems.All.Count);
        Assert.Equal(200, problems.All.Distinct().Count());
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
        Assert.Equal(["mine", "theirs"], problems.All);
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

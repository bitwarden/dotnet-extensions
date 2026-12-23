using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Endpoints;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardEndpointExtensionsTests
{
    [Fact]
    public void WithStandards_Endpoint_GetsTheFilterAndTheConvention()
    {
        var builder = new Recording().WithStandards();
        var endpoint = Endpoint();

        builder.Build(endpoint);

        Assert.Single(endpoint.FilterFactories);
        Assert.Contains(StandardEndpointMetadata.Instance, endpoint.Metadata);
    }

    [Fact]
    public void WithStandards_EndpointsOwnConventionAddedLater_RunsFirst()
    {
        var builder = new Recording().WithStandards();
        var standardsHadRun = (bool?)null;
        builder.Add(endpoint => standardsHadRun = endpoint.Metadata.Contains(StandardEndpointMetadata.Instance));
        var endpoint = Endpoint();

        builder.Build(endpoint);

        Assert.False(standardsHadRun);
        Assert.Contains(StandardEndpointMetadata.Instance, endpoint.Metadata);
    }

    [Fact]
    public void WithStandards_NoBuilder_Refused()
    {
        var actual = Assert.Throws<ArgumentNullException>(() => ((Recording)null!).WithStandards());

        Assert.Equal("builder", actual.ParamName);
    }

    private static string Handler() => string.Empty;

    private static RouteEndpointBuilder Endpoint()
    {
        var endpoint = new RouteEndpointBuilder(_ => Task.CompletedTask, RoutePatternFactory.Parse("api/v1/widgets"), 0)
        {
            ApplicationServices = new ServiceCollection().AddOptions().AddSingleton<StandardEndpointProblems>().BuildServiceProvider(),
        };
        endpoint.Metadata.Add(typeof(StandardEndpointExtensionsTests).GetMethod(nameof(Handler), BindingFlags.NonPublic | BindingFlags.Static)!);

        return endpoint;
    }

    private sealed class Recording : IEndpointConventionBuilder
    {
        private readonly List<Action<EndpointBuilder>> _conventions = [];
        private readonly List<Action<EndpointBuilder>> _finally = [];

        public void Add(Action<EndpointBuilder> convention) => _conventions.Add(convention);

        public void Finally(Action<EndpointBuilder> finallyConvention) => _finally.Add(finallyConvention);

        public void Build(EndpointBuilder endpoint)
        {
            foreach (var convention in _conventions.Concat(_finally))
            {
                convention(endpoint);
            }
        }
    }
}

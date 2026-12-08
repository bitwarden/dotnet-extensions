using System.Security.Claims;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Authorization.Tests;

/// <summary>
/// Each extension adds its middleware to the pipeline.
/// </summary>
public sealed class CallerAuthorizationApplicationBuilderExtensionsTests
{
    private static readonly Guid Organization = new("a0000000-0000-4000-8000-0000000000aa");
    private static readonly Guid Person = new("a1000000-0000-4000-8000-00000000000a");

    // The pipeline is built when the service starts, so a product service missing its standing doesn't start.
    [Fact]
    public void UseCurrentStanding_NoCurrentStandingRegistered_PipelineFailsToBuild()
    {
        var app = new ApplicationBuilder(new ServiceCollection().BuildServiceProvider());

        app.UseCurrentStanding();

        var failure = Assert.Throws<InvalidOperationException>(() => app.Build());
        Assert.Equal(
            "A product service authorizes a person from their current standing, and no ICurrentStanding is registered. "
            + "Register the implementation the standing's owner provides.",
            failure.Message);
    }

    [Fact]
    public async Task UseCurrentStanding_ResolvesTheStandingBeforeTheRestOfThePipeline()
    {
        var services = new ServiceCollection().AddSingleton<ICurrentStanding, OwnerEverywhere>().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        CallerStanding? seen = null;

        app.UseCurrentStanding();
        app.Run(http =>
        {
            seen = CallerStanding.Of(http);
            return Task.CompletedTask;
        });

        var http = new DefaultHttpContext
        {
            RequestServices = services,
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(CurrentContext.SubjectClaim, Person.ToString()),
                    new Claim(CallerRole.OrganizationClaim, Organization.ToString()),
                ],
                "Bearer")),
        };
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(), "GetWidget"));

        await app.Build()(http);

        Assert.Equal(OrganizationRole.Owner, seen?.Role);
    }

    // The kind of service is read from IServiceIdentity, the one place it is said, so a host never states it again. The
    // refusal comes first, so a refused request never asks for the person's standing.
    [Fact]
    public async Task UseCallerContext_ProductService_RefusesAHeaderOnlyServicesSendThenResolvesTheStanding()
    {
        var standing = new OwnerEverywhere();
        var services = new ServiceCollection()
            .AddSingleton<IServiceIdentity>(new TestServiceIdentity(isProductService: true))
            .AddSingleton<ICurrentStanding>(standing)
            .BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        CallerStanding? seen = null;

        app.UseCallerContext();
        app.Run(http =>
        {
            seen = CallerStanding.Of(http);
            return Task.CompletedTask;
        });
        var pipeline = app.Build();

        var refused = PersonsRequest(services);
        refused.Request.Headers[BitwardenHeaders.Organization] = Organization.ToString();
        await pipeline(refused);

        Assert.Equal(StatusCodes.Status400BadRequest, refused.Response.StatusCode);
        Assert.Null(seen);
        Assert.Equal(0, standing.Asked);

        await pipeline(PersonsRequest(services));

        Assert.Equal(OrganizationRole.Owner, seen?.Role);
        Assert.Equal(1, standing.Asked);
    }

    [Fact]
    public void UseCallerContext_ProductServiceWithoutCurrentStanding_PipelineFailsToBuild()
    {
        var app = new ApplicationBuilder(new ServiceCollection()
            .AddSingleton<IServiceIdentity>(new TestServiceIdentity(isProductService: true))
            .BuildServiceProvider());

        app.UseCallerContext();

        Assert.Throws<InvalidOperationException>(() => app.Build());
    }

    // A domain service believes another service's context only from the call's context token: one asserted in a header
    // alone is refused.
    [Fact]
    public async Task UseCallerContext_DomainService_RefusesAServicesContextWithoutItsToken()
    {
        var services = new ServiceCollection()
            .AddSingleton<IServiceIdentity>(new TestServiceIdentity(isProductService: false))
            .BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        var reached = false;

        app.UseCallerContext();
        app.Run(_ =>
        {
            reached = true;
            return Task.CompletedTask;
        });

        var http = new DefaultHttpContext
        {
            RequestServices = services,
            Response = { Body = new MemoryStream() },
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(InternalCaller.ClientClaim, "internal.caller")], "Bearer")),
        };
        http.Request.Headers[BitwardenHeaders.Organization] = Organization.ToString();
        await app.Build()(http);

        Assert.Equal(StatusCodes.Status401Unauthorized, http.Response.StatusCode);
        Assert.False(reached);
    }

    private static DefaultHttpContext PersonsRequest(IServiceProvider services)
    {
        var http = new DefaultHttpContext
        {
            RequestServices = services,
            Response = { Body = new MemoryStream() },
            User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(CurrentContext.SubjectClaim, Person.ToString()),
                    new Claim(CallerRole.OrganizationClaim, Organization.ToString()),
                ],
                "Bearer")),
        };
        http.SetEndpoint(new Endpoint(null, new EndpointMetadataCollection(), "GetWidget"));
        return http;
    }

    /// <summary>
    /// An owner of every organization, counting how often a person's membership is asked for.
    /// </summary>
    private sealed class OwnerEverywhere : ICurrentStanding
    {
        public int Asked { get; private set; }

        public Task<MemberStanding?> MembershipAsync(Guid person, Guid organization, CancellationToken cancellationToken = default)
        {
            Asked++;
            return Task.FromResult<MemberStanding?>(MemberStanding.Of(OrganizationRole.Owner));
        }

        public Task<Guid?> ProviderOfAsync(Guid organization, CancellationToken cancellationToken = default) =>
            Task.FromResult<Guid?>(null);

        public Task<ProviderRole?> ProviderRoleAsync(Guid person, Guid provider, CancellationToken cancellationToken = default) =>
            Task.FromResult<ProviderRole?>(null);
    }
}

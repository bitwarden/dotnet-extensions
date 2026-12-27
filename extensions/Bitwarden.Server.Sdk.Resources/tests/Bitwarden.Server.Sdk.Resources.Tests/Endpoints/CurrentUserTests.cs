using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class CurrentUserTests
{
    private static readonly Guid User = new("b2000000-0000-4000-8000-00000000000b");

    [Fact]
    public async Task BindAsync_ContextNamesAUser_IsThatUser()
    {
        var actual = await CurrentUser.BindAsync(Request(User));

        Assert.Equal(User, actual.Id);
    }

    [Fact]
    public async Task BindAsync_ContextNamesNoUser_Forbidden()
    {
        var actual = await Assert.ThrowsAsync<ForbiddenException>(async () => await CurrentUser.BindAsync(Request(null)));

        Assert.Equal("The user is required.", actual.Message);
    }

    [Fact]
    public async Task BindAsync_NoRequest_Refused()
    {
        var actual = await Assert.ThrowsAsync<ArgumentNullException>(async () => await CurrentUser.BindAsync(null!));

        Assert.Equal("context", actual.ParamName);
    }

    private static DefaultHttpContext Request(Guid? user) => new()
    {
        RequestServices = new ServiceCollection()
            .AddSingleton<IContext>(new Caller(user))
            .BuildServiceProvider(),
    };

    private sealed class Caller(Guid? user) : IContext
    {
        public Guid? OrganizationId => null;

        public Guid? UserId => user;

        public Guid? ProviderId => null;
    }
}

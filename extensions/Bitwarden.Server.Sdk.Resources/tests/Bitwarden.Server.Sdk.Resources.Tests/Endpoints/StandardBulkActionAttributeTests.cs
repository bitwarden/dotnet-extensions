using System.Reflection;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class StandardBulkActionAttributeTests
{
    [Fact]
    public void Action_Given_PostToItsSuffix()
    {
        var actual = new StandardBulkActionAttribute("api/v1/members", "Confirm");

        Assert.Equal(["POST"], actual.HttpMethods);
        Assert.Equal("~/api/v1/members:bulk-confirm", actual.Template);
        Assert.Equal("confirm", actual.Action);
        Assert.Equal(200, actual.SuccessStatus(returnsValue: true));
        Assert.False(((IStandardOperation)actual).IsRead);
    }

    [Fact]
    public void Action_NotGiven_IsTheMethodsName()
    {
        var actual = typeof(Handlers).GetMethod(nameof(Handlers.RevokeAccess))!
            .GetCustomAttribute<StandardBulkActionAttribute>()!;

        Assert.Equal("revoke-access", actual.Action);
        Assert.Equal("~/api/v1/members:bulk-revoke-access", actual.Template);
    }

    [Fact]
    public void Action_NameOfAnotherBulkOperation_Refused()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => new StandardBulkActionAttribute("api/v1/members", "Delete"));

        Assert.Equal(
            "'delete' cannot be the name of a bulk action: it would publish api/v1/members:bulk-delete, which is "
            + "the bulk delete operation. Bulk actions share a namespace with the other bulk operations.",
            actual.Message);
    }

    [Fact]
    public void Defaults_AllOrNothingTargetedEitherWay()
    {
        var actual = new StandardBulkActionAttribute("api/v1/members", "confirm");

        Assert.Equal(Atomicity.AllOrNothing, actual.Supports);
        Assert.Equal(Targeting.Either, actual.Targeting);
    }

    private static class Handlers
    {
        [StandardBulkAction("api/v1/members")]
        public static void RevokeAccess()
        {
        }
    }
}

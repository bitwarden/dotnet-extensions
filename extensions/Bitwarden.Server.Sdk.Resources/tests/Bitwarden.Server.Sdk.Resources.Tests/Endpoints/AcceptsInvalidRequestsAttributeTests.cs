using Bitwarden.Server.Sdk.Resources.Endpoints;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// The attribute, declared on a class, lets a request that failed binding through to each of its handlers.
/// </summary>
public sealed class AcceptsInvalidRequestsAttributeTests
{
    [Fact]
    public void OnTheClass_AppliesToEveryHandler()
    {
        Assert.True(RequestBodyCheck.AcceptsInvalid(typeof(LenientClass).GetMethod(nameof(LenientClass.Any))!));
    }

    [AcceptsInvalidRequests]
    private static class LenientClass
    {
        public static void Any()
        {
        }
    }
}

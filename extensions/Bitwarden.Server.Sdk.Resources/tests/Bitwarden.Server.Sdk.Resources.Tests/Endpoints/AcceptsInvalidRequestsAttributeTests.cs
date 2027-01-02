using Bitwarden.Server.Sdk.Resources.Endpoints;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

public sealed class AcceptsInvalidRequestsAttributeTests
{
    [Fact]
    public void AcceptsInvalid_AttributeOnTheClass_TrueForItsHandler()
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

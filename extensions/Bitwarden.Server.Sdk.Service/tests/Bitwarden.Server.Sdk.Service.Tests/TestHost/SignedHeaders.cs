using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Context;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

internal static class SignedHeaders
{
    public static void Keep(HttpContext http)
    {
        var headers = http.Request.Headers;

        if (!ContextHeader.TryParse(
                headers[BitwardenHeaders.Context].Count == 1 ? headers[BitwardenHeaders.Context][0] : """{"v":1}""",
                out var context,
                out _))
        {
            return;
        }

        http.Features.Set<IVerifiedContextFeature>(new VerifiedContextFeature
        {
            Context = new VerifiedContext(
                Owner(headers, BitwardenHeaders.Organization),
                Owner(headers, BitwardenHeaders.User),
                Owner(headers, BitwardenHeaders.Provider),
                context,
                "a-context-token",
                ContextToken.Asserted),
        });
    }

    private static Guid? Owner(IHeaderDictionary headers, string name) =>
        Guid.TryParse(headers[name].FirstOrDefault(), out var owner) ? owner : null;
}

using Bitwarden.Server.Sdk.Errors;
using Bitwarden.Server.Sdk.Resources;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ParityGateAttribute : Attribute, IAuthorizesOperation
{
    public ValueTask AuthorizeAsync(HttpContext context) =>
        context.Request.Headers["X-Gate"] == "closed" ? throw new ForbiddenException("The gate is closed.") : ValueTask.CompletedTask;
}

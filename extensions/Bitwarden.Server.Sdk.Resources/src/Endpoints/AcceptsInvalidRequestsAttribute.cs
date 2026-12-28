namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Lets a handler run for a request that failed binding or validation.
/// </summary>
/// <remarks>
/// A body that cannot be read binds as null, and its bytes are in the request's
/// <see cref="UnreadableRequestBody"/> feature. A route, query or header value the framework cannot parse is
/// still refused with a <c>400</c>.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AcceptsInvalidRequestsAttribute : Attribute;

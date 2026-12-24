
namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// The removal of every targeted resource.
/// </summary>
/// <typeparam name="T">The resource being removed.</typeparam>
/// <remarks>
/// A request naming neither <c>ids</c> nor a <c>filter</c> is refused.
/// </remarks>
public sealed record BulkDelete<T> : BulkTargeting<T> where T : Resource;

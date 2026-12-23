using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// What every bulk operation checks of the request itself, before any resource is touched.
/// </summary>
/// <remarks>
/// A request that breaks one of these rules is rejected whole, in either atomicity mode.
/// Each operation chooses and documents its own limit, of at most 1,000 resources on a <c>[StandardBulk…]</c> operation.
/// </remarks>
public static class BulkRequests
{
    /// <summary>
    /// Refuses a request naming more than an operation's documented maximum.
    /// </summary>
    /// <param name="count">How many it names.</param>
    /// <param name="maximum">How many the operation allows.</param>
    /// <param name="pointer">The member that names them: <c>/ids</c> or <c>/data</c>.</param>
    /// <exception cref="InvalidRequestException">It names too many.</exception>
    public static void RequireAtMost(int count, int maximum, string pointer)
    {
        if (count > maximum)
        {
            throw new InvalidRequestException(
                $"{count:N0} were named and this operation takes at most {maximum:N0} at a time.",
                pointer);
        }
    }

    /// <summary>
    /// Refuses a list of identifiers naming any resource twice.
    /// </summary>
    /// <param name="ids">The identifiers, as the caller sent them.</param>
    /// <exception cref="InvalidRequestException">One appears twice; pointed at its second appearance.</exception>
    /// <remarks>
    /// Identifiers are compared without regard to case.
    /// </remarks>
    public static void RequireDistinct(IReadOnlyList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var index = 0; index < ids.Count; index++)
        {
            if (!seen.Add(ids[index]))
            {
                throw new InvalidRequestException(
                    "The same item is named more than once.", $"/ids/{index}");
            }
        }
    }
}

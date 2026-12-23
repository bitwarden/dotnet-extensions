using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// What a bulk operation did.
/// </summary>
/// <remarks>
/// It counts the resources rather than returning them, which would leave the response unbounded.
/// </remarks>
public sealed record BulkResult
{
    /// <summary>
    /// How many resources succeeded, and on a best-effort run how many did not.
    /// </summary>
    public required IDictionary<string, object?> Meta { get; init; }

    /// <summary>
    /// Why each failed resource failed. Best-effort only.
    /// </summary>
    /// <remarks>
    /// Each error carries the status the single-resource operation would have returned: <c>404</c> for an
    /// identifier that names nothing, <c>422</c> for a rule the resource broke.
    /// </remarks>
    public IReadOnlyList<Error>? Errors { get; init; }

    /// <summary>
    /// States that an all-or-nothing operation affected a number of resources.
    /// </summary>
    /// <param name="affected">How many.</param>
    public static BulkResult Affected(int affected) =>
        new() { Meta = new Dictionary<string, object?> { ["affectedCount"] = affected } };

    /// <summary>
    /// States what a best-effort operation managed.
    /// </summary>
    /// <param name="affected">How many resources succeeded.</param>
    /// <param name="failures">Why each of the others did not.</param>
    /// <remarks>
    /// <c>failedCount</c> is present even when it is zero.
    /// </remarks>
    public static BulkResult BestEffort(int affected, IReadOnlyList<Error> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);

        return new BulkResult
        {
            Meta = new Dictionary<string, object?>
            {
                ["affectedCount"] = affected,
                ["failedCount"] = failures.Count,
            },
            Errors = failures.Count == 0 ? null : failures,
        };
    }
}

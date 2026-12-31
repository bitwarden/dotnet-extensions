namespace Bitwarden.Server.Sdk.RateLimiting;

/// <summary>
/// One limit: at most <see cref="Limit"/> requests matching <see cref="Endpoint"/> in any <see cref="Period"/>.
/// </summary>
public sealed class IpRateLimitRule
{
    /// <summary>
    /// The endpoint pattern: <c>*</c> for every request, or <c>verb:path</c> with <c>*</c> for any
    /// run of characters and <c>?</c> for any one (<c>post:*</c>, <c>post:/connect/token</c>, <c>*:/accounts/*</c>,
    /// <c>post:/api/v1/widgets/*/actions/archive</c>). Matched whole against the request's
    /// <c>verb:path</c> and <c>*:path</c>, without case.
    /// </summary>
    public string Endpoint { get; set; } = "*";

    /// <summary>
    /// The period: a whole number and <c>s</c>, <c>m</c>, <c>h</c> or <c>d</c> in lower case (<c>1s</c>, <c>60m</c>,
    /// <c>1d</c>), at most 365 days.
    /// </summary>
    public string Period { get; set; } = "1m";

    /// <summary>
    /// How many requests the period allows.
    /// </summary>
    public int Limit { get; set; }

    /// <summary>
    /// For a token endpoint: a request whose form names exactly one <c>grant_type</c> counts only
    /// when it is one of these. A request naming none, or naming one more than once, still counts.
    /// Empty, and every matching request counts. Lets a rule count sign-ins without counting a
    /// token endpoint's other grants, such as a session exchanged for a product's token.
    /// </summary>
    public List<string> Grants { get; set; } = [];
}

using System.Text.Json.Serialization;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// The resources a bulk operation acts on, named by identifier or by expression.
/// </summary>
/// <typeparam name="T">The resource being acted on.</typeparam>
/// <remarks>
/// A request carrying both <see cref="Ids"/> and <see cref="Filter"/>, or neither, is refused.
/// </remarks>
public abstract record BulkTargeting<T> where T : Resource
{
    /// <summary>
    /// The resources to act on, by identifier.
    /// </summary>
    public IReadOnlyList<string>? Ids { get; init; }

    /// <summary>
    /// The resources to act on, by expression.
    /// </summary>
    public Query? Filter { get; init; }

    /// <summary>
    /// The operation's behavior when some of the resources fail.
    /// </summary>
    /// <remarks>
    /// Read from the <c>atomic</c> query parameter, not from the body.
    /// </remarks>
    [JsonIgnore]
    public Atomicity Atomicity { get; internal set; } = Atomicity.AllOrNothing;
}

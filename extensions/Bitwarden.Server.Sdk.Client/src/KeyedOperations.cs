using System.Reflection;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Idempotency;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// The operations a service's contract marks as honoring an <c>Idempotency-Key</c>
/// (<see cref="IdempotencyKeys.Extension"/>): the only ones a client sends a key to.
/// </summary>
internal sealed class KeyedOperations
{
    private readonly IReadOnlyList<(string Method, string[] Path, bool Marked)> _operations;

    private KeyedOperations(IReadOnlyList<(string Method, string[] Path, bool Marked)> operations) => _operations = operations;

    /// <summary>
    /// None: a client whose assembly embeds no contract sends no keys.
    /// </summary>
    public static KeyedOperations None { get; } = new([]);

    /// <summary>
    /// How many operations the contract marks.
    /// </summary>
    public int Count => _operations.Count(operation => operation.Marked);

    /// <summary>
    /// The marked operations in a contract.
    /// </summary>
    /// <param name="contract">The service's OpenAPI document.</param>
    public static KeyedOperations FromContract(Stream contract)
    {
        ArgumentNullException.ThrowIfNull(contract);

        var found = new List<(string, string[], bool)>();
        foreach (var (path, item) in JsonNode.Parse(contract)?["paths"]?.AsObject() ?? [])
        {
            foreach (var (method, operation) in item?.AsObject() ?? [])
            {
                // A path item also holds fields that are not operations, such as parameters.
                if (operation is JsonObject described)
                {
                    var marked = described[IdempotencyKeys.Extension] is JsonValue value && value.TryGetValue<bool>(out var honors) && honors;
                    found.Add((method, PathPattern.Segments(path), marked));
                }
            }
        }

        return new KeyedOperations(found);
    }

    /// <summary>
    /// The marked operations in the contract a client assembly embeds as <c>openapi.json</c>.
    /// </summary>
    /// <param name="client">The client package's assembly.</param>
    /// <returns>The operations; none when the assembly embeds no contract.</returns>
    public static KeyedOperations FromAssembly(Assembly client)
    {
        ArgumentNullException.ThrowIfNull(client);

        using var contract = client.GetManifestResourceStream("openapi.json");

        return contract is null ? None : FromContract(contract);
    }

    /// <summary>
    /// Whether a request goes to a marked operation. The operation is the one of the request's method whose path the
    /// address ends with, since a callee may be reached under a path prefix its contract doesn't name. Of several, it is
    /// the one with the longest path, then the one with the fewest parameters.
    /// </summary>
    /// <param name="method">The request's method.</param>
    /// <param name="address">The request's address.</param>
    public bool Accepts(HttpMethod method, Uri? address) =>
        _operations
            .Where(operation =>
                string.Equals(operation.Method, method.Method, StringComparison.OrdinalIgnoreCase)
                && PathPattern.Matches(address, operation.Path))
            .OrderByDescending(operation => operation.Path.Length)
            .ThenBy(operation => operation.Path.Count(PathPattern.IsWildcard))
            .FirstOrDefault()
            .Marked;
}

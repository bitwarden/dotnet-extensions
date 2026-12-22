using System.Text.Json.Nodes;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// What <c>Create</c> returns in a head migration test snippet, which runs against the code from
/// after the change once its migrations have been applied.
/// </summary>
public sealed class HeadContext
{
    /// <summary>
    /// Creates the context for a head snippet.
    /// </summary>
    /// <param name="services">The snippet's services.</param>
    /// <param name="input">What the base snippet wrote to <see cref="BaseContext.Output"/>.</param>
    public HeadContext(IServiceProvider services, JsonObject input)
    {
        Services = services;
        Input = input;
    }

    /// <summary>
    /// The snippet's services, with every schema's <see cref="DatabaseOptions"/> pointing at the
    /// database under test.
    /// </summary>
    public IServiceProvider Services { get; }

    /// <summary>
    /// What the base snippet wrote to <see cref="BaseContext.Output"/>.
    /// </summary>
    public JsonObject Input { get; }
}

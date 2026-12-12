using System.Text.Json.Nodes;

namespace Bitwarden.Server.Sdk.Database.Testing;

/// <summary>
/// What <c>Create</c> returns in a base migration test snippet, which runs against the code and
/// database from before the change.
/// </summary>
public sealed class BaseContext
{
    /// <summary>
    /// Creates the context for a base snippet.
    /// </summary>
    /// <param name="services">The snippet's services.</param>
    public BaseContext(IServiceProvider services)
    {
        Services = services;
    }

    /// <summary>
    /// The snippet's services, with every schema's <see cref="DatabaseOptions"/> pointing at the
    /// database under test.
    /// </summary>
    public IServiceProvider Services { get; }

    /// <summary>
    /// Data handed to the head snippet as its <see cref="HeadContext.Input"/>.
    /// </summary>
    public JsonObject Output { get; } = [];
}

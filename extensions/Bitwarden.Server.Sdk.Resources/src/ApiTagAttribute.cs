namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Names and explains the section an endpoints class's operations appear under.
/// </summary>
/// <remarks>
/// Without a name, the section is the endpoints class's name, without its <c>Endpoints</c> suffix,
/// split into words. Give a name where that split is wrong, such as for an acronym.
/// </remarks>
/// <param name="name">
/// The section's name. Defaults to the endpoints class's name, without its <c>Endpoints</c> suffix,
/// split into words.
/// </param>
[AttributeUsage(AttributeTargets.Class)]
public sealed class ApiTagAttribute(string? name = null) : Attribute
{
    /// <summary>
    /// The section's name, or null to split the endpoints class's name into words.
    /// </summary>
    public string? Name { get; } = name;

    /// <summary>
    /// What the resources in this section are, in a sentence or two.
    /// </summary>
    public string? Description { get; init; }
}

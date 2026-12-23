namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// A document carrying exactly one resource.
/// </summary>
/// <remarks>
/// Lets the platform read the resource without knowing the document's type argument.
/// </remarks>
internal interface ISingleResourceDocument
{
    /// <summary>
    /// The resource the document carries.
    /// </summary>
    Resource Resource { get; }

    /// <summary>
    /// Where a created resource can be read, when its handler named somewhere else.
    /// </summary>
    string? Location => null;
}

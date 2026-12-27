namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Marks an action as one of the standard resource operations.
/// </summary>
public interface IStandardOperation
{
    /// <summary>
    /// The status code this kind of operation returns when it succeeds.
    /// </summary>
    int SuccessStatusCode { get; }

    /// <summary>
    /// True when the operation only reads.
    /// </summary>
    bool IsRead => false;
}

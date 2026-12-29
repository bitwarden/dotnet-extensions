namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Marks an action as one of the standard resource operations.
/// </summary>
public interface IStandardOperation
{
    /// <summary>
    /// The status code the operation succeeds with.
    /// </summary>
    /// <param name="returnsValue">True when the handler returns a value.</param>
    int SuccessStatus(bool returnsValue);

    /// <summary>
    /// True when the operation only reads.
    /// </summary>
    bool IsRead => false;
}

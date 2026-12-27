namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// The direction a field is ordered in.
/// </summary>
public enum SortDirection
{
    /// <summary>
    /// Smallest first: A before Z, older before newer.
    /// </summary>
    Ascending,

    /// <summary>
    /// Largest first: Z before A, newer before older.
    /// </summary>
    Descending,
}

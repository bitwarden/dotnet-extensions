using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// A standard bulk operation, with the atomicity modes and the targeting it accepts.
/// </summary>
internal interface IBulkOperation : IStandardOperation
{
    /// <summary>
    /// The atomicity modes the operation offers.
    /// </summary>
    Atomicity Supports { get; }

    /// <summary>
    /// The ways a caller may name the resources.
    /// </summary>
    Targeting Targeting { get; }
}

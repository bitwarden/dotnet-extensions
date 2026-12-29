namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// What a bulk operation does when some of the resources fail.
/// </summary>
/// <remarks>
/// The caller chooses with the <c>atomic</c> query parameter, limited to what the operation supports.
/// An operation must read the parameter even where it supports only one mode.
/// </remarks>
[Flags]
public enum Atomicity
{
    /// <summary>
    /// No resource changes unless every resource succeeds: <c>atomic=true</c>, and the default.
    /// </summary>
    AllOrNothing = 1,

    /// <summary>
    /// Each resource succeeds or fails on its own: <c>atomic=false</c>.
    /// </summary>
    /// <remarks>
    /// One resource's failure neither prevents nor undoes another's success.
    /// </remarks>
    BestEffort = 2,
}

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// A plain body the platform could not read.
/// </summary>
/// <param name="StatusCode">422 for a body that is not the JSON the operation takes, 415 for one that is not JSON in UTF-8.</param>
/// <param name="Key">The failure's key, in the form an MVC controller's model state uses.</param>
/// <param name="Message">The error, in the words an MVC controller uses. Empty for a body that is not JSON.</param>
internal sealed record BodyFailure(int StatusCode, string Key, string Message);

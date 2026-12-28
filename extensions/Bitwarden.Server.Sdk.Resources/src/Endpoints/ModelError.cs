namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// One failure, keyed as an MVC controller's model state keys it: <c>Data.Email</c>, <c>Items[1].Name</c>.
/// </summary>
/// <param name="Key">The key of the value that failed.</param>
/// <param name="Message">The error message.</param>
internal readonly record struct ModelError(string Key, string Message);

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// An action invoked upon every targeted resource, taking no input of its own.
/// </summary>
/// <typeparam name="T">The resource being acted on.</typeparam>
public sealed record BulkAction<T> : BulkTargeting<T> where T : Resource;

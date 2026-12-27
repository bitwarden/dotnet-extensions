namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A page of resources, and the number there are in total.
/// </summary>
/// <typeparam name="T">The resource.</typeparam>
/// <param name="Items">The resources on this page.</param>
/// <param name="Total">The number of resources across every page.</param>
public readonly record struct Paged<T>(IReadOnlyList<T> Items, int Total);

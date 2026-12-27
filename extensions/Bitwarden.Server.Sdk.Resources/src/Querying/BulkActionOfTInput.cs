namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// An action invoked upon every targeted resource, with input applied to each.
/// </summary>
/// <typeparam name="T">The resource being acted on.</typeparam>
/// <typeparam name="TInput">The input the single-resource action takes as its body.</typeparam>
public sealed record BulkAction<T, TInput> : BulkTargeting<T> where T : Resource
{
    /// <summary>
    /// The action's input: one body for every resource, or one each in the order of <c>ids</c>.
    /// </summary>
    public BulkInput<TInput>? Data { get; init; }
}

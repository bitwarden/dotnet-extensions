namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// What checking or provisioning found or did for one object on the broker.
/// </summary>
/// <param name="Status">What happened to the object.</param>
/// <param name="Description">The object, with what is wrong with it when it failed.</param>
/// <param name="Source">For <see cref="TopologyStatus.Waiting"/>, the name its consumers wait on in <see cref="TopologyGate"/>.</param>
internal sealed record TopologyOutcome(TopologyStatus Status, string Description, string? Source = null);

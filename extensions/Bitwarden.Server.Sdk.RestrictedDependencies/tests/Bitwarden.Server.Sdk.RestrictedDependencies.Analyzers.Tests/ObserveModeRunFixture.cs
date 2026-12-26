using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace Bitwarden.Server.Sdk.RestrictedDependencies.Analyzers.Tests;

public sealed class ObserveModeRunFixture : IAsyncLifetime
{
    public ImmutableArray<Diagnostic> Diagnostics { get; private set; }

    public async ValueTask InitializeAsync() =>
        Diagnostics = await ToolHost.RunAsync(observe: true, enableObservations: true);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

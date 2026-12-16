using Microsoft.AspNetCore.Http.Features;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// One service's request pipeline, as its own hosting layer gave it to the server, without that layer's context type.
/// </summary>
internal interface IServiceApplication
{
    /// <summary>
    /// Creates the service's context for a request the host's server received.
    /// </summary>
    object CreateContext(IFeatureCollection features);

    /// <summary>
    /// Runs the request through the service's pipeline.
    /// </summary>
    Task ProcessRequestAsync(object context);

    /// <summary>
    /// Ends the request in the service's hosting layer.
    /// </summary>
    void DisposeContext(object context, Exception? exception);
}

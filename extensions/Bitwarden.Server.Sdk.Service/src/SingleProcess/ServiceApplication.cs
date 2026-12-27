using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http.Features;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// A service's own hosting layer, which creates each request's scope, logging and diagnostics as it would on its own.
/// </summary>
internal sealed class ServiceApplication<TContext>(IHttpApplication<TContext> application) : IServiceApplication
    where TContext : notnull
{
    public object CreateContext(IFeatureCollection features) => application.CreateContext(features);

    public Task ProcessRequestAsync(object context) => application.ProcessRequestAsync((TContext)context);

    public void DisposeContext(object context, Exception? exception) => application.DisposeContext((TContext)context, exception);
}

using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace Bitwarden.Server.Sdk.Service.SingleProcess;

/// <summary>
/// The host server's application: it hands each request to the service listening on the port it arrived on, whose own
/// hosting layer then handles it as it would on its own.
/// </summary>
internal sealed class RequestDispatcher(IReadOnlyDictionary<int, ServiceServer> servers) : IHttpApplication<DispatchContext>
{
    public DispatchContext CreateContext(IFeatureCollection contextFeatures)
    {
        var port = contextFeatures.Get<IHttpConnectionFeature>()?.LocalPort ?? 0;
        if (servers.TryGetValue(port, out var server) && server.Application is { } application)
        {
            return new DispatchContext(application, application.CreateContext(contextFeatures), contextFeatures);
        }

        return new DispatchContext(null, null, contextFeatures);
    }

    public Task ProcessRequestAsync(DispatchContext context)
    {
        if (context.Application is null)
        {
            // Before its service has started, between it stopping and the server stopping, or on a port no service
            // listens on.
            context.Features.GetRequiredFeature<IHttpResponseFeature>().StatusCode = StatusCodes.Status503ServiceUnavailable;
            return Task.CompletedTask;
        }

        return context.Application.ProcessRequestAsync(context.Context!);
    }

    public void DisposeContext(DispatchContext context, Exception? exception) =>
        context.Application?.DisposeContext(context.Context!, exception);
}

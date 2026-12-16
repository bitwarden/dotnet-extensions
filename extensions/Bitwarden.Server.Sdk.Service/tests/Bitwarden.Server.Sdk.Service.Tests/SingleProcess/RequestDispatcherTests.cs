using Bitwarden.Server.Sdk.Service.SingleProcess;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http.Features;

namespace Bitwarden.Server.Sdk.Service.Tests.SingleProcess;

public sealed class RequestDispatcherTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARequest_GoesToTheServiceStartedOnItsPort()
    {
        var alpha = new Recording();
        var beta = new Recording();
        var dispatcher = new RequestDispatcher(new Dictionary<int, ServiceServer>
        {
            [5001] = await StartedAsync(alpha),
            [5002] = await StartedAsync(beta),
        });

        var context = dispatcher.CreateContext(Request(5002));
        await dispatcher.ProcessRequestAsync(context);
        dispatcher.DisposeContext(context, null);

        Assert.Equal(0, alpha.Processed);
        Assert.Equal(1, beta.Processed);
        Assert.Equal(1, beta.Disposed);
    }

    // Between a service stopping and the web server stopping, or on a port no service holds, nothing answers but 503.
    [Theory]
    [InlineData(5001)]
    [InlineData(5009)]
    public async Task ARequest_OnAPortNoStartedServiceHolds_Gets503(int port)
    {
        var stopped = new ServiceServer(["http://127.0.0.1:5001"]);
        var dispatcher = new RequestDispatcher(new Dictionary<int, ServiceServer> { [5001] = stopped });
        var request = Request(port);

        await dispatcher.ProcessRequestAsync(dispatcher.CreateContext(request));

        Assert.Equal(503, request.Get<IHttpResponseFeature>()!.StatusCode);
    }

    // A service that has stopped answers nothing more: its requests get 503 until the web server stops.
    [Fact]
    public async Task ARequest_ToAServiceThatHasStopped_Gets503()
    {
        var alpha = new Recording();
        var server = await StartedAsync(alpha);
        var dispatcher = new RequestDispatcher(new Dictionary<int, ServiceServer> { [5001] = server });
        await server.StopAsync(Token);
        var request = Request(5001);

        await dispatcher.ProcessRequestAsync(dispatcher.CreateContext(request));

        Assert.Equal(503, request.Get<IHttpResponseFeature>()!.StatusCode);
        Assert.Equal(0, alpha.Processed);
    }

    private static async Task<ServiceServer> StartedAsync(Recording application)
    {
        var server = new ServiceServer(["http://127.0.0.1:0"]);
        await server.StartAsync(application, Token);
        return server;
    }

    private static FeatureCollection Request(int port)
    {
        var features = new FeatureCollection();
        features.Set<IHttpConnectionFeature>(new HttpConnectionFeature { LocalPort = port });
        features.Set<IHttpResponseFeature>(new HttpResponseFeature());
        return features;
    }

    private sealed class Recording : IHttpApplication<object>
    {
        public int Processed { get; private set; }

        public int Disposed { get; private set; }

        public object CreateContext(IFeatureCollection contextFeatures) => new();

        public Task ProcessRequestAsync(object context)
        {
            Processed++;
            return Task.CompletedTask;
        }

        public void DisposeContext(object context, Exception? exception) => Disposed++;
    }
}

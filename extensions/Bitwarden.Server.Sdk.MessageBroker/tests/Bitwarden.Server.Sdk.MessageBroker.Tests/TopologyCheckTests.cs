using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

public class TopologyCheckTests
{
    [Fact(Timeout = 30 * 1000)]
    public async Task AnUnreachableBrokerIsCheckedAgainAndDoesNotStopTheService()
    {
        using var host = Build(new() { ["RabbitUri"] = "amqp://guest:guest@localhost:1/" },
            services => services.AddPublisher<UserCreatedPayload, UserCreated>("user.events"), out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await WaitForLogAsync(host, LogLevel.Warning, "Couldn't check the message broker's topology yet; trying again in 00:00:02.");
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
        Assert.DoesNotContain(host.Services.GetFakeLogCollector().GetSnapshot(), record => record.Level == LogLevel.Critical);
    }

    [Fact(Timeout = 30 * 1000)]
    public async Task AMalformedAzureConnectionStringDoesNotStopTheHostFromStarting()
    {
        using var host = Build(new() { ["AzureServiceBusConnectionString"] = "malformed" },
            services => services.AddSubscriber<UserCreatedPayload, UserCreated>("user.events", "vault"), out var exitCode);
        await host.StartAsync(TestContext.Current.CancellationToken);

        await WaitForLogAsync(host, LogLevel.Warning, "Couldn't check the message broker's topology yet; trying again in 00:00:01.");
        await host.StopAsync(TestContext.Current.CancellationToken);

        Assert.Null(exitCode());
    }

    internal static IHost Build(Dictionary<string, string?> config, Action<IServiceCollection> configure, out Func<int?> exitCode)
    {
        var host = new HostBuilder()
            .ConfigureAppConfiguration(configuration => configuration.AddInMemoryCollection(config))
            .ConfigureServices(services =>
            {
                services.AddFakeLogging();
                configure(services);
                services.AddOptions<MessagingOptions>().BindConfiguration("");
            })
            .Build();
        int? code = null;
        host.Services.GetServices<IHostedService>().OfType<TopologyStartupService>().Single().SetExitCode = value => code = value;
        exitCode = () => code;
        return host;
    }

    internal static async Task WaitForLogAsync(IHost host, LogLevel level, string text)
    {
        var logs = host.Services.GetFakeLogCollector();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!logs.GetSnapshot().Any(record => record.Level == level && record.Message.Contains(text)))
        {
            Assert.True(DateTime.UtcNow < deadline, $"Nothing at {level} containing \"{text}\" was logged.");
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }

    internal static async Task WaitForStopAsync(IHost host)
    {
        var stopping = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (!stopping.IsCancellationRequested)
        {
            Assert.True(DateTime.UtcNow < deadline, "The service didn't stop. It logged:\n" + string.Join('\n',
                host.Services.GetFakeLogCollector().GetSnapshot().Select(record => $"{record.Level}: {record.Message} {record.Exception?.GetType().Name} {record.Exception?.Message}")));
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }
    }
}

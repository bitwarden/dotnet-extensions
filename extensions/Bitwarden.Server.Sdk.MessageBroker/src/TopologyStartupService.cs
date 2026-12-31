using Bitwarden.Server.Sdk.Environment;
using Bitwarden.Server.Sdk.Infrastructure;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Creates the topology this service registered (<see cref="MessagingOptions.AutoProvisionTopology"/>), or
/// checks that the broker has it (<see cref="MessagingOptions.VerifyTopologyAtStartup"/>). If something
/// can't be created, is missing, or the service isn't allowed to use it, logs what's wrong and stops the
/// service with exit code 1. If the broker can't be reached, keeps retrying.
/// </summary>
/// <remarks>
/// Provisioning creates what is missing and leaves what exists alone, whoever made it. It doesn't
/// create the topics it subscribes to or the queues it sends to, which their owners create; it logs a
/// warning naming each queue it sends to that isn't there. Each consumer waits until its own subscription
/// or command queue is ready.
/// </remarks>
/// <param name="options">Whether to check the topology.</param>
/// <param name="infrastructure">The requirements the service's registrations declared.</param>
/// <param name="gate">Holds the consumers back, and knows whether the service provisions.</param>
/// <param name="topology">The broker's topology, or null with the in-memory channel, which has none.</param>
/// <param name="lifetime">Stops the service.</param>
/// <param name="logger">The logger.</param>
internal sealed class TopologyStartupService(
    IOptions<MessagingOptions> options,
    IOptions<InfrastructureOptions> infrastructure,
    TopologyGate gate,
    IBrokerTopology? topology,
    IHostApplicationLifetime lifetime,
    ILogger<TopologyStartupService> logger) : BackgroundService
{
    /// <summary>
    /// Sets the process exit code; tests replace it so a stopped test host doesn't fail the run.
    /// </summary>
    internal Action<int> SetExitCode { get; set; } = code => Environment.ExitCode = code;

    /// <summary>
    /// Whether a service with these options creates its topology: as set, or when self-hosted. Never with
    /// the in-memory channel, which has none.
    /// </summary>
    internal static bool ShouldProvision(MessagingOptions options, Func<IBitwardenEnvironment> environment) =>
        (options.UsesAzureServiceBus || !string.IsNullOrEmpty(options.RabbitUri))
        && (options.AutoProvisionTopology ?? environment().SelfHosted);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await RunAsync(stoppingToken);

        // A host that is stopping cancels the consumers' wait instead.
        if (!lifetime.ApplicationStopping.IsCancellationRequested)
        {
            gate.Open();
        }
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        var provision = gate.Provisions;
        if (topology is null || (!provision && !options.Value.VerifyTopologyAtStartup))
        {
            return;
        }

        var expected = ExpectedTopology.From(infrastructure.Value.Requirements);
        if (expected.IsEmpty)
        {
            return;
        }

        var action = provision ? "provision" : "check";
        // Kept across attempts, so a retry doesn't report what an earlier one created as already there.
        var created = new List<TopologyOutcome>();
        var delay = ResubscribeLoop.InitialDelay;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var outcomes = new List<TopologyOutcome>();
                await foreach (var outcome in provision
                    ? topology.ProvisionAsync(expected, stoppingToken)
                    : topology.CheckAsync(expected, stoppingToken))
                {
                    (outcome.Status == TopologyStatus.Created ? created : outcomes).Add(outcome);
                }

                if (Has(outcomes, TopologyStatus.Failed))
                {
                    Stop(provision, outcomes, created);
                    return;
                }

                var waiting = outcomes.Where(outcome => outcome.Status == TopologyStatus.Waiting).ToList();
                if (waiting.Count == 0)
                {
                    if (provision)
                    {
                        // The exchange or queue of one it also consumes was provisioned above.
                        var sentTo = await topology.CheckSentToAsync(expected.SentToQueues.Except(expected.CommandQueues), stoppingToken)
                            .ToListAsync(stoppingToken);
                        LogProvisioned(outcomes, sentTo, created);
                    }
                    else
                    {
                        LogChecked(outcomes);
                    }

                    return;
                }

                foreach (var source in expected.Sources.Except(waiting.Select(outcome => outcome.Source)))
                {
                    gate.Open(source!);
                }

                logger.LogWarning("Couldn't {Action} the message broker's topology yet: {Reason} Trying again in {Delay}.", action,
                    $"Waiting for {string.Join("; ", waiting.Select(outcome => outcome.Description).Distinct())}.", delay);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Couldn't {Action} the message broker's topology yet; trying again in {Delay}.", action, delay);
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            delay = ResubscribeLoop.NextDelay(delay);
        }
    }

    private void Stop(bool provision, List<TopologyOutcome> outcomes, List<TopologyOutcome> created)
    {
        if (provision)
        {
            if (created.Count > 0)
            {
                logger.LogInformation("Created topology this service needs on the message broker before stopping: {Created}.",
                    Describe(created, TopologyStatus.Created));
            }

            logger.LogCritical(
                "The service couldn't create topology it needs on the message broker: {Problems}. " +
                "If the broker's topology is already provisioned, set AutoProvisionTopology to false; otherwise, give the service the rights to create it. Stopping.",
                Describe(outcomes, TopologyStatus.Failed));
        }
        else
        {
            logger.LogCritical(
                "The message broker is missing topology this service needs, or the service may not use it: {Problems}. " +
                "Provision the broker's topology, or set AutoProvisionTopology to true, then start the service again. Stopping.",
                Describe(outcomes, TopologyStatus.Failed));
        }

        SetExitCode(1);
        lifetime.StopApplication();
    }

    private void LogProvisioned(List<TopologyOutcome> outcomes, List<TopologyOutcome> sentTo, List<TopologyOutcome> created)
    {
        if (Has(outcomes, TopologyStatus.LeftAsIs))
        {
            logger.LogWarning("Provisioning left these as they are, since the service may not change them: {Notes}.",
                Describe(outcomes, TopologyStatus.LeftAsIs));
        }

        if (Has(sentTo, TopologyStatus.Failed))
        {
            logger.LogWarning("This service sends to command queues that aren't ready on the message broker: {Queues}. " +
                "A send to one fails until its owner creates it and this service has the right to send to it.",
                Describe(sentTo, TopologyStatus.Failed));
        }

        if (created.Count > 0)
        {
            logger.LogInformation("Created topology this service needs on the message broker: {Created}.",
                Describe(created, TopologyStatus.Created));
        }
        else if (!Has(sentTo, TopologyStatus.Failed))
        {
            logger.LogInformation("The message broker already has the topology this service needs ({Checked} objects).",
                CountReady(outcomes) + sentTo.Count);
        }
    }

    private void LogChecked(List<TopologyOutcome> outcomes)
    {
        var ready = CountReady(outcomes);
        if (!Has(outcomes, TopologyStatus.Unchecked))
        {
            logger.LogInformation("The message broker has the topology this service needs ({Checked} objects checked).", ready);
        }
        else if (ready == 0)
        {
            logger.LogInformation("None of this service's topology can be checked on this broker: {Unchecked}.",
                Describe(outcomes, TopologyStatus.Unchecked));
        }
        else
        {
            logger.LogInformation("The message broker has the {Checked} objects checked; these can't be checked on this broker: {Unchecked}.",
                ready, Describe(outcomes, TopologyStatus.Unchecked));
        }
    }

    private static bool Has(List<TopologyOutcome> outcomes, TopologyStatus status) => outcomes.Any(outcome => outcome.Status == status);

    private static int CountReady(List<TopologyOutcome> outcomes) => outcomes.Count(outcome => outcome.Status == TopologyStatus.Ready);

    private static string Describe(List<TopologyOutcome> outcomes, TopologyStatus status) =>
        string.Join("; ", outcomes.Where(outcome => outcome.Status == status).Select(outcome => outcome.Description));
}

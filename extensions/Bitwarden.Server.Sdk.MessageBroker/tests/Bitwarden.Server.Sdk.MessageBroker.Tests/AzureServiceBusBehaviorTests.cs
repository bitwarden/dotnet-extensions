using Azure.Messaging.ServiceBus;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using DotNet.Testcontainers.Networks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

[Collection(AzureServiceBusCollection.Name)]
public class AzureServiceBusBehaviorTests : BehaviorTests
{
    private readonly AzureServiceBusFixture _fixture;

    public AzureServiceBusBehaviorTests(AzureServiceBusFixture fixture)
    {
        _fixture = fixture;
    }

    protected override string TopicName => "behavior";

    // ASB topology is pre-declared in the emulator JSON config, so the multi-family topic name
    // must match the name declared there — a dynamic "{TopicName}-events" would not exist on
    // the broker. The base class default works for Channel and Rabbit, which provision topology
    // on demand.
    protected override string MultiFamilyTopicName => "user-events";

    protected override Dictionary<string, string?> CreateConfig() =>
        new() { { "AzureServiceBusConnectionString", _fixture.GetConnectionString() }, { "VerifyTopologyAtStartup", "false" } };

    // All subscriptions are pre-declared on the shared host so CreateSecondaryInstanceAsync
    // can return the same host. Each SubscribeAsync() call creates an independent receiver,
    // making concurrent calls on the same subscriber singleton behave as competing consumers.
    protected override Task<IHost> CreateSecondaryInstanceAsync(IHost originalHost, string? subscriptionName = null) =>
        Task.FromResult(originalHost);

    // The emulator's configuration gives the subscription a MaxDeliveryCount of 10; a message
    // abandoned on its tenth delivery moves to the subscription's dead-letter subqueue.
    protected override async Task<DeliveryLimitedSubscription> CreateDeliveryLimitedSubscriptionAsync()
    {
        var host = await CreateInstanceAsync();
        return new DeliveryLimitedSubscription(
            host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey),
            host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey),
            Deliveries: 10,
            async messageId =>
            {
                await using var client = new ServiceBusClient(_fixture.GetConnectionString());
                await using var deadLetters = client.CreateReceiver(TopicName, SubscriptionName,
                    new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
                // Other tests can leave dead-lettered messages on the shared subscription.
                var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
                while (DateTime.UtcNow < deadline)
                {
                    var message = await deadLetters.ReceiveMessageAsync(TimeSpan.FromSeconds(2), TestContext.Current.CancellationToken);
                    if (message is null)
                    {
                        continue;
                    }

                    await deadLetters.CompleteMessageAsync(message, TestContext.Current.CancellationToken);
                    if (message.MessageId == messageId)
                    {
                        return;
                    }
                }
                Assert.Fail($"Message {messageId} wasn't in the subscription's dead-letter queue.");
            });
    }

    protected override async Task<bool> TryInjectInvalidMessageAsync(string topicName)
    {
        // Publish a JSON null body directly to the topic so the subscriber receives a message
        // that deserializes to null and exercises the dead-letter path.
        await using var client = new ServiceBusClient(_fixture.GetConnectionString());
        await using var sender = client.CreateSender(topicName);
        await sender.SendMessageAsync(
            new ServiceBusMessage(BinaryData.FromString("null")),
            TestContext.Current.CancellationToken);
        return true;
    }

    protected override async Task<bool> TryInjectMalformedJsonMessageAsync(string topicName)
    {
        // Publish a malformed JSON body so the subscriber hits the catch(Exception) block
        // in the deserializer and exercises the dead-letter path for thrown exceptions.
        await using var client = new ServiceBusClient(_fixture.GetConnectionString());
        await using var sender = client.CreateSender(topicName);
        await sender.SendMessageAsync(
            new ServiceBusMessage(BinaryData.FromBytes("{"u8.ToArray())),
            TestContext.Current.CancellationToken);
        return true;
    }

    // Use an unreachable endpoint so the Azure SDK surfaces ServiceBusException when it
    // exhausts its retry policy; this is mapped to BrokerUnavailableException.
    private const string UnreachableConnectionString =
        "Endpoint=sb://localhost:1;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";

    protected override Dictionary<string, string?> CreateBrokerDownConfig() =>
        new() { { "AzureServiceBusConnectionString", UnreachableConnectionString }, { "VerifyTopologyAtStartup", "false" } };

    // ASB connects lazily: ReceiveMessagesAsync fails with ServiceBusException when the
    // endpoint is unreachable, which is mapped to BrokerDisconnectedException. No separate
    // "stop" step is needed — the failure occurs on the first receive attempt.
    protected override Task<(Dictionary<string, string?>, Func<Task>)?>
        TrySetupDroppableBrokerAsync() =>
        Task.FromResult<(Dictionary<string, string?>, Func<Task>)?>(
            (CreateBrokerDownConfig()!, () => Task.CompletedTask));

    [Fact(Timeout = 60 * 1000)]
    public async Task HostedConsumerOnAQuietSubscription_IsReportedHealthy()
    {
        var host = await BuildHostAsync(services =>
        {
            services.AddHealthChecks();
            services.AddSingleton<ItemRecorder>();
            services.AddMessageConsumer<MyItemPayload, MyItem, RecordingItemConsumer>(TopicName, SubscriptionName);
        });

        var report = await WaitForHealthAsync(host, report => report.Status == HealthStatus.Healthy);

        Assert.Equal(HealthStatus.Healthy, report.Status);
        Assert.Empty(host.Services.GetRequiredService<ItemRecorder>().Received);
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task HostedConsumerThatCannotReachTheBroker_IsReportedFailing()
    {
        var failing = $"'{SubscriptionKey}' cannot receive from the message broker, and is trying again.";
        var host = await BuildHostAsync(CreateBrokerDownConfig(), services =>
        {
            services.AddHealthChecks();
            services.AddSingleton<ItemRecorder>();
            services.AddMessageConsumer<MyItemPayload, MyItem, RecordingItemConsumer>(TopicName, SubscriptionName);
        });

        var report = await WaitForHealthAsync(host, report => report.Entries.Single().Value.Description == failing);

        Assert.Equal(HealthStatus.Degraded, report.Status);
        Assert.Equal(failing, report.Entries.Single().Value.Description);
    }

    private static async Task<HealthReport> WaitForHealthAsync(IHost host, Func<HealthReport, bool> reached)
    {
        var health = host.Services.GetRequiredService<HealthCheckService>();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(40);
        var report = await health.CheckHealthAsync(TestContext.Current.CancellationToken);
        while (!reached(report) && DateTime.UtcNow < deadline)
        {
            await Task.Delay(200, TestContext.Current.CancellationToken);
            report = await health.CheckHealthAsync(TestContext.Current.CancellationToken);
        }

        return report;
    }

    [Fact(Timeout = 60 * 1000)]
    public async Task OversizedMessageThrows()
    {
        // Azure Service Bus standard tier enforces a 256 KB per-message limit.
        // Publishing a larger payload should throw ServiceBusException.
        var host = await BuildHostAsync(services => services.AddPublisher<OversizedPayload, OversizedVariant>(TopicName));
        var publisher = host.Services.GetRequiredKeyedService<Publisher<OversizedPayload, OversizedVariant>>(MessageBrokerKeys.Publisher<OversizedPayload>(TopicName));
        var oversizedPayload = new string('x', 300 * 1024); // ~300 KB > 256 KB limit
        await Assert.ThrowsAsync<ServiceBusException>(() =>
            publisher.Publish(new OversizedVariant(oversizedPayload)).SendAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// Verifies that calling <see cref="Envelope{T}.RequeueAsync"/> after the iterator has been
    /// disposed (receiver closed, and the message abandoned with it) completes without error, covering
    /// the <c>receiver.IsClosed</c> branch.
    /// </summary>
    [Fact(Timeout = 60 * 1000)]
    public async Task AbandonOnClosedReceiverCompletesCleanly()
    {
        var host = await BuildHostAsync(services =>
        {
            services.AddPublisher<MyItemPayload, MyItem>(TopicName);
            services.AddSubscriber<MyItemPayload, MyItem>(TopicName, SubscriptionName);
        });
        var publisher = host.Services.GetRequiredKeyedService<Publisher<MyItemPayload, MyItem>>(PublisherKey);
        var subscriber = host.Services.GetRequiredKeyedService<ISubscriber<MyItemPayload, MyItem>>(SubscriptionKey);

        await publisher.Publish(new MyItem(1)).SendAsync(TestContext.Current.CancellationToken);

        Envelope<MyItemPayload, MyItem>? captured = null;
        await foreach (var envelope in subscriber.SubscribeAsync(TestContext.Current.CancellationToken))
        {
            captured = envelope;
            break; // disposes the iterator → await using var receiver runs → IsClosed = true
        }

        // Exercise the MessageId and TraceId property getters on the ASB envelope.
        Assert.NotNull(captured!.MessageId);
        _ = captured.TraceId; // null when no tracing active; exercises the getter

        // Receiver is now closed and has already abandoned the message; RequeueAsync must not touch it.
        await captured.RequeueAsync(cancellationToken: TestContext.Current.CancellationToken);
    }

    // ASB subscriptions are persistent and accumulate messages across tests. Drain all
    // subscriptions before each test to prevent cross-test pollution.
    public override async ValueTask InitializeAsync()
    {
        await using var client = new ServiceBusClient(_fixture.GetConnectionString());
        await DrainAsync(client, TopicName, SubscriptionName);
        await DrainAsync(client, TopicName, "pm");
        await DrainAsync(client, TopicName, "sm");
    }

    private static async Task DrainAsync(ServiceBusClient client, string topic, string subscription)
    {
        await using var receiver = client.CreateReceiver(topic, subscription,
            new ServiceBusReceiverOptions { ReceiveMode = ServiceBusReceiveMode.ReceiveAndDelete });
        IReadOnlyList<ServiceBusReceivedMessage> batch;
        do
        {
            batch = await receiver.ReceiveMessagesAsync(maxMessages: 100, maxWaitTime: TimeSpan.FromSeconds(1));
        } while (batch.Count > 0);
    }

    /// <summary>
    /// A misconfigured subscription — its Correlation filter selects <c>user.deleted</c>, but the
    /// client is registered as a <see cref="UserCreatedPayload"/> subscriber. The broker filter
    /// passes the mismatched message through; the subscriber's defensive x-bw-payload-family
    /// check must catch it, dead-letter the message, and never yield it to the consumer.
    /// </summary>
    [Fact(Timeout = 60 * 1000)]
    public async Task MismatchedFamilyIsDeadLetteredByDefensiveCheck()
    {
        const string MisconfiguredTopic = "misconfigured";
        const string MisfilteredSubscription = "misfiltered";

        var host = await BuildHostAsync(services =>
        {
            services.AddPublisher<UserDeletedPayload, UserDeleted>(MisconfiguredTopic);
            services.AddSubscriber<UserCreatedPayload, UserCreated>(MisconfiguredTopic, MisfilteredSubscription);
        });

        var deletedPublisher = host.Services.GetRequiredKeyedService<Publisher<UserDeletedPayload, UserDeleted>>(
            MessageBrokerKeys.Publisher<UserDeletedPayload>(MisconfiguredTopic));
        var misfiltered = host.Services.GetRequiredKeyedService<ISubscriber<UserCreatedPayload, UserCreated>>(
            $"{MisconfiguredTopic}/{MisfilteredSubscription}");

        await deletedPublisher.Publish(new UserDeleted(Guid.NewGuid(), "test")).SendAsync(TestContext.Current.CancellationToken);

        // Prove the subscriber never yields the mismatched message. The cancellation fires once
        // we've given the receiver enough time to see (and dead-letter) the message.
        using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        receiveCts.CancelAfter(TimeSpan.FromSeconds(5));
        var receivedAny = false;
        try
        {
            await foreach (var _ in misfiltered.SubscribeAsync(receiveCts.Token))
            {
                receivedAny = true;
                break;
            }
        }
        catch (OperationCanceledException) { /* expected: subscriber drained nothing yieldable */ }

        Assert.False(receivedAny, "Defensive check should have dead-lettered the mismatched family before yielding.");

        // The message must land in the subscription's dead-letter queue.
        await using var sbClient = new ServiceBusClient(_fixture.GetConnectionString());
        await using var dlqReceiver = sbClient.CreateReceiver(MisconfiguredTopic, MisfilteredSubscription,
            new ServiceBusReceiverOptions { SubQueue = SubQueue.DeadLetter });
        var deadLettered = await dlqReceiver.ReceiveMessageAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.NotNull(deadLettered);
        Assert.Equal(UserDeletedPayload.WireName, deadLettered.ApplicationProperties["x-bw-payload-family"]);
        Assert.Equal(
            $"This subscription on topic '{MisconfiguredTopic}' receives family '{UserCreatedPayload.WireName}', but the message " +
            $"is family '{UserDeletedPayload.WireName}'. Check the subscription's binding or filter.",
            deadLettered.DeadLetterReason);
    }
}

public sealed record OversizedVariant(string Data) : OversizedPayload.ISole;

public class OversizedPayload : Payload<OversizedPayload, OversizedVariant, OversizedVariant>, IPayloadVariants<OversizedPayload>, IPayloadWireName<OversizedPayload>
{
    public static string WireName => "oversized";
    public static IReadOnlyList<(Type, string)> Variants => [(typeof(OversizedVariant), nameof(OversizedVariant))];
}

[CollectionDefinition(Name)]
public class AzureServiceBusCollection : ICollectionFixture<AzureServiceBusFixture>
{
    public const string Name = "AzureServiceBus";
}

public class AzureServiceBusFixture : IAsyncLifetime
{
    private INetwork? _network;
    private IContainer? _sqlContainer;
    private IContainer? _emulatorContainer;
    private string? _configFile;

    private const string SqlPassword = "Password!123";
    private const string SqlAlias = "sqlserver";

    public string GetConnectionString()
    {
        var port = _emulatorContainer!.GetMappedPublicPort(5672);
        return $"Endpoint=sb://localhost:{port};SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";
    }

    public async ValueTask InitializeAsync()
    {
        _network = new NetworkBuilder().Build();
        await _network.CreateAsync(TestContext.Current.CancellationToken);

        _sqlContainer = new ContainerBuilder()
            .WithImage(ServiceBusTestEmulator.SqlServerImage)
            .WithEnvironment("ACCEPT_EULA", "Y")
            .WithEnvironment("MSSQL_SA_PASSWORD", SqlPassword)
            .WithNetwork(_network)
            .WithNetworkAliases(SqlAlias)
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilMessageIsLogged("SQL Server is now ready for client connections\\."))
            .Build();

        await _sqlContainer.StartAsync(TestContext.Current.CancellationToken);

        // Topology must be declared via this JSON config because the Azure Service Bus emulator
        // does not expose an HTTP management endpoint — the container only publishes port 5672
        // (AMQP). ServiceBusAdministrationClient defaults to the standard HTTPS management URL
        // derived from the endpoint host and does not honor UseDevelopmentEmulator=true for URL
        // selection, so runtime admin-API provisioning (which would let the ASB tests mirror the
        // Rabbit PreStartAsync pattern) connects to localhost:80 and fails. Revisit if a future
        // emulator image exposes the admin HTTP endpoint, or if the SDK adds a dedicated
        // emulator-aware admin client constructor — at that point we could drop this JSON and
        // declare topology per-test from the infrastructure requirements.
        _configFile = Path.Combine(Path.GetTempPath(), $"sb-emulator-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(_configFile, """
            {
              "UserConfig": {
                "Namespaces": [
                  {
                    "Name": "sbemulatorns",
                    "Properties": {
                      "MaxAllowedConnections": 100
                    },
                    "Queues": [
                      {
                        "Name": "commands",
                        "Properties": {
                          "DeadLetteringOnMessageExpiration": false,
                          "DefaultMessageTimeToLive": "PT1H",
                          "DuplicateDetectionHistoryTimeWindow": "PT20S",
                          "ForwardDeadLetteredMessagesTo": "",
                          "ForwardTo": "",
                          "LockDuration": "PT30S",
                          "MaxDeliveryCount": 10,
                          "RequiresDuplicateDetection": false,
                          "RequiresSession": false
                        }
                      },
                      {
                        "Name": "slow-commands",
                        "Properties": {
                          "DeadLetteringOnMessageExpiration": false,
                          "DefaultMessageTimeToLive": "PT1H",
                          "DuplicateDetectionHistoryTimeWindow": "PT20S",
                          "ForwardDeadLetteredMessagesTo": "",
                          "ForwardTo": "",
                          "LockDuration": "PT5S",
                          "MaxDeliveryCount": 10,
                          "RequiresDuplicateDetection": false,
                          "RequiresSession": false
                        }
                      }
                    ],
                    "Topics": [
                      {
                        "Name": "slow",
                        "Properties": {
                          "DefaultMessageTimeToLive": "PT1H",
                          "RequiresDuplicateDetection": false
                        },
                        "Subscriptions": [
                          {
                            "Name": "slow",
                            "Properties": {
                              "DeadLetteringOnMessageExpiration": false,
                              "DefaultMessageTimeToLive": "PT1H",
                              "ForwardDeadLetteredMessagesTo": "",
                              "ForwardTo": "",
                              "LockDuration": "PT5S",
                              "MaxDeliveryCount": 10,
                              "RequiresSession": false
                            }
                          }
                        ]
                      },
                      {
                        "Name": "behavior",
                        "Properties": {
                          "DefaultMessageTimeToLive": "PT1H",
                          "RequiresDuplicateDetection": false
                        },
                        "Subscriptions": [
                          {
                            "Name": "behavior",
                            "Properties": {
                              "DeadLetteringOnMessageExpiration": false,
                              "DefaultMessageTimeToLive": "PT1H",
                              "ForwardDeadLetteredMessagesTo": "",
                              "ForwardTo": "",
                              "LockDuration": "PT30S",
                              "MaxDeliveryCount": 10,
                              "RequiresSession": false
                            }
                          },
                          {
                            "Name": "pm",
                            "Properties": {
                              "DeadLetteringOnMessageExpiration": false,
                              "DefaultMessageTimeToLive": "PT1H",
                              "ForwardDeadLetteredMessagesTo": "",
                              "ForwardTo": "",
                              "LockDuration": "PT30S",
                              "MaxDeliveryCount": 10,
                              "RequiresSession": false
                            }
                          },
                          {
                            "Name": "sm",
                            "Properties": {
                              "DeadLetteringOnMessageExpiration": false,
                              "DefaultMessageTimeToLive": "PT1H",
                              "ForwardDeadLetteredMessagesTo": "",
                              "ForwardTo": "",
                              "LockDuration": "PT30S",
                              "MaxDeliveryCount": 10,
                              "RequiresSession": false
                            }
                          }
                        ]
                      },
                      {
                        "Name": "misconfigured",
                        "Properties": {
                          "DefaultMessageTimeToLive": "PT1H",
                          "RequiresDuplicateDetection": false
                        },
                        "Subscriptions": [
                          {
                            "Name": "misfiltered",
                            "Properties": {
                              "DeadLetteringOnMessageExpiration": false,
                              "DefaultMessageTimeToLive": "PT1H",
                              "ForwardDeadLetteredMessagesTo": "",
                              "ForwardTo": "",
                              "LockDuration": "PT30S",
                              "MaxDeliveryCount": 10,
                              "RequiresSession": false
                            },
                            "Rules": [
                              {
                                "Name": "FamilyFilter",
                                "Properties": {
                                  "FilterType": "Correlation",
                                  "CorrelationFilter": {
                                    "Properties": {
                                      "x-bw-payload-family": "user.deleted"
                                    }
                                  }
                                }
                              }
                            ]
                          }
                        ]
                      },
                      {
                        "Name": "user-events",
                        "Properties": {
                          "DefaultMessageTimeToLive": "PT1H",
                          "RequiresDuplicateDetection": false
                        },
                        "Subscriptions": [
                          {
                            "Name": "vault",
                            "Properties": {
                              "DeadLetteringOnMessageExpiration": false,
                              "DefaultMessageTimeToLive": "PT1H",
                              "ForwardDeadLetteredMessagesTo": "",
                              "ForwardTo": "",
                              "LockDuration": "PT30S",
                              "MaxDeliveryCount": 10,
                              "RequiresSession": false
                            },
                            "Rules": [
                              {
                                "Name": "FamilyFilter",
                                "Properties": {
                                  "FilterType": "Correlation",
                                  "CorrelationFilter": {
                                    "Properties": {
                                      "x-bw-payload-family": "user.created"
                                    }
                                  }
                                }
                              }
                            ]
                          },
                          {
                            "Name": "organizations",
                            "Properties": {
                              "DeadLetteringOnMessageExpiration": false,
                              "DefaultMessageTimeToLive": "PT1H",
                              "ForwardDeadLetteredMessagesTo": "",
                              "ForwardTo": "",
                              "LockDuration": "PT30S",
                              "MaxDeliveryCount": 10,
                              "RequiresSession": false
                            },
                            "Rules": [
                              {
                                "Name": "FamilyFilter",
                                "Properties": {
                                  "FilterType": "Correlation",
                                  "CorrelationFilter": {
                                    "Properties": {
                                      "x-bw-payload-family": "user.deleted"
                                    }
                                  }
                                }
                              }
                            ]
                          }
                        ]
                      }
                    ]
                  }
                ],
                "Logging": {
                  "Type": "File"
                }
              }
            }
            """);

        _emulatorContainer = new ContainerBuilder()
            .WithImage(ServiceBusTestEmulator.EmulatorImage)
            .WithEnvironment("ACCEPT_EULA", "Y")
            .WithEnvironment("SQL_SERVER", SqlAlias)
            .WithEnvironment("MSSQL_SA_PASSWORD", SqlPassword)
            .WithNetwork(_network)
            .WithBindMount(_configFile, "/ServiceBus_Emulator/ConfigFiles/Config.json")
            .WithPortBinding(5672, true)
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilMessageIsLogged("Emulator Service is Successfully Up!"))
            .Build();

        await _emulatorContainer.StartAsync(TestContext.Current.CancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        if (_emulatorContainer != null)
        {
            await _emulatorContainer.DisposeAsync();
        }

        if (_sqlContainer != null)
        {
            await _sqlContainer.DisposeAsync();
        }

        if (_network != null)
        {
            await _network.DisposeAsync();
        }

        if (_configFile != null)
        {
            File.Delete(_configFile);
        }
    }
}

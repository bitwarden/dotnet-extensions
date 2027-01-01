using System.Diagnostics.CodeAnalysis;
using Bitwarden.Server.Sdk.Infrastructure;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Extension methods for registering message broker services.</summary>
public static class MessageBrokerServiceCollectionExtensions
{
    /// <summary>
    /// Registers a keyed <see cref="Publisher{TPayload, TCeiling}"/> for the given topic name.
    /// The service key is the composite <c>"{topic}#{WireName}"</c> — use
    /// <see cref="MessageBrokerKeys.Publisher{TPayload}(string)"/> to construct it, or spell it
    /// literally at a <see cref="FromKeyedServicesAttribute"/> injection site.
    /// </summary>
    public static IServiceCollection AddPublisher<TPayload, TCeiling>(this IServiceCollection services, string name)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
        => AddPublisherCore<TPayload, TCeiling>(services, name, MessageBrokerKeys.Publisher<TPayload>(name));

    /// <summary>
    /// As <see cref="AddPublisher{TPayload, TCeiling}"/>, under
    /// <see cref="MessageBrokerKeys.DirectPublisher{TPayload}"/>'s key. For an outbox, which registers its
    /// own publisher under the usual key.
    /// </summary>
    public static IServiceCollection AddDirectPublisher<TPayload, TCeiling>(this IServiceCollection services, string name)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
        => AddPublisherCore<TPayload, TCeiling>(services, name, MessageBrokerKeys.DirectPublisher<TPayload>(name));

    private static IServiceCollection AddPublisherCore<TPayload, TCeiling>(IServiceCollection services, string name, string serviceKey)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
    {
        // DI time enforcement of valid payload variant chain.
        ChainValidator<TPayload, TCeiling>.ThrowIfInvalid();
        ClaimTopicFamily<TPayload>(services, name);
        AddBrokerInfrastructure(services);

        var publisherKey = MessageBrokerKeys.Publisher<TPayload>(name);
        AddFamilySerializer<TPayload>(services, name);
        services.TryAddKeyedSingleton<ChannelTopic<TPayload, TCeiling>>(publisherKey, (sp, _) =>
            new ChannelTopic<TPayload, TCeiling>(
                sp.GetRequiredService<IOptionsMonitor<MessageTopicOptions<TPayload>>>().Get(name).SubscriptionNames,
                sp.GetServices<ChannelEscrowRegistration<TPayload, TCeiling>>(),
                sp.GetRequiredService<MessageBrokerMetrics>(),
                name));
        services.TryAddKeyedSingleton<Publisher<TPayload, TCeiling>>(serviceKey, (sp, _) =>
        {
            var options = sp.GetRequiredService<IOptions<MessagingOptions>>().Value;
            var serializer = sp.GetRequiredKeyedService<IMessageSerializer>(publisherKey);
            var metrics = sp.GetRequiredService<MessageBrokerMetrics>();
            if (options.UsesAzureServiceBus)
            {
                return new AzureServiceBusPublisher<TPayload, TCeiling>(sp.GetRequiredService<AzureServiceBusConnection>().Client, name, serializer, metrics);
            }
            if (!string.IsNullOrEmpty(options.RabbitUri))
            {
                return new RabbitPublisher<TPayload, TCeiling>(sp.GetRequiredService<RabbitConnection>(),
                    exchangeName: name, routingKey: TPayload.WireName, mandatory: false, serializer, metrics);
            }
            return new ChannelPublisher<TPayload, TCeiling>(sp.GetRequiredKeyedService<ChannelTopic<TPayload, TCeiling>>(publisherKey), name, metrics,
                options.MaxDeliveryCount, sp.GetRequiredService<ILogger<ChannelPublisher<TPayload, TCeiling>>>(), serializer);
        });

        MessagingRequirements.DeclarePublisher(services, name, TPayload.WireName);

        return services;
    }

    /// <summary>
    /// Registers a keyed <see cref="ISubscriber{TPayload, TCeiling}"/> for the given topic name.
    /// </summary>
    /// <remarks>
    /// Each unique <paramref name="subscriptionName"/> receives every message independently,
    /// while multiple instances sharing the same subscription name compete for each message
    /// (pub/sub fan-out with per-group competing consumers). The resolved service key is
    /// <c>name/subscriptionName</c>.
    /// </remarks>
    public static IServiceCollection AddSubscriber<TPayload, TCeiling>(this IServiceCollection services, string name, string subscriptionName)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
    {
        // DI time enforcement of valid payload variant chain.
        ChainValidator<TPayload, TCeiling>.ThrowIfInvalid();
        ClaimTopicFamily<TPayload>(services, name);
        ClaimTopicSubscription<TPayload>(services, name, subscriptionName);
        var subscriptionKey = MessageBrokerKeys.Subscription(name, subscriptionName);
        var publisherKey = MessageBrokerKeys.Publisher<TPayload>(name);

        AddBrokerInfrastructure(services);

        AddFamilySerializer<TPayload>(services, name);
        services.Configure<MessageTopicOptions<TPayload>>(name, opts => opts.SubscriptionNames.Add(subscriptionName));
        services.TryAddKeyedSingleton<ChannelTopic<TPayload, TCeiling>>(publisherKey, (sp, _) =>
            new ChannelTopic<TPayload, TCeiling>(
                sp.GetRequiredService<IOptionsMonitor<MessageTopicOptions<TPayload>>>().Get(name).SubscriptionNames,
                sp.GetServices<ChannelEscrowRegistration<TPayload, TCeiling>>(),
                sp.GetRequiredService<MessageBrokerMetrics>(),
                name));
        // Register ChannelTopic as IHostedService exactly once per (TPayload, name) so it stops
        // last in the LIFO shutdown sequence — after all consumers. ChannelTopic.StopAsync drains
        // remaining channel messages to escrow before sealing writers. We use a private marker
        // type to detect duplicates independently of the keyed-singleton registration (which
        // AddPublisher may have already created for the same topic).
        var marker = new ChannelTopicLifetimeMarker(typeof(TPayload), name);
        if (!services.Any(d => d.ServiceType == typeof(ChannelTopicLifetimeMarker)
                               && marker.Equals(d.ImplementationInstance)))
        {
            services.AddSingleton(marker);
            services.AddSingleton<IHostedService>(sp => sp.GetRequiredKeyedService<ChannelTopic<TPayload, TCeiling>>(publisherKey));
        }

        services.TryAddKeyedSingleton<ISubscriber<TPayload, TCeiling>>(subscriptionKey, (sp, _) =>
        {
            var options = sp.GetRequiredService<IOptions<MessagingOptions>>().Value;
            var serializer = sp.GetRequiredKeyedService<IMessageSerializer>(publisherKey);
            var metrics = sp.GetRequiredService<MessageBrokerMetrics>();
            if (options.UsesAzureServiceBus)
            {
                return new BrokerSubscriber<TPayload, TCeiling>(
                    new AzureServiceBusReceiver(sp.GetRequiredService<AzureServiceBusConnection>(), name, subscriptionName, options.MaxLockRenewalDuration),
                    name, serializer, metrics, subscriptionKey, sp.GetRequiredService<TopologyGate>());
            }
            if (!string.IsNullOrEmpty(options.RabbitUri))
            {
                return new BrokerSubscriber<TPayload, TCeiling>(
                    new RabbitQueueReceiver(sp.GetRequiredService<RabbitConnection>(), RabbitQueueReceiver.SubscriptionQueueName(name, subscriptionName), name),
                    name, serializer, metrics, subscriptionKey, sp.GetRequiredService<TopologyGate>());
            }
            return new ChannelSubscriber<TPayload, TCeiling>(sp.GetRequiredKeyedService<ChannelTopic<TPayload, TCeiling>>(publisherKey).GetOrAddSubscription(subscriptionName).Reader, name, metrics);
        });

        services.AddSingleton(new ChannelSubscriberDescriptor(typeof(TPayload), subscriptionKey));

        MessagingRequirements.DeclareSubscription(services, name, subscriptionName, TPayload.WireName);

        return services;
    }

    /// <summary>
    /// Registers a keyed <see cref="ISubscriber{TPayload, TCeiling}"/> and a <typeparamref name="TConsumer"/>
    /// hosted service that consumes messages from the given topic in the same process.
    /// </summary>
    /// <remarks>
    /// <para>
    /// This is the preferred registration for the in-memory channel backend, where the consumer
    /// must run in the same host as the publisher. It is equally valid for Azure Service Bus and
    /// Rabbit when the consumer is co-located.
    /// </para>
    /// <para>
    /// <typeparamref name="TConsumer"/> is registered as scoped and resolved from a fresh
    /// <see cref="IServiceScope"/> per message, so handlers can inject scoped dependencies
    /// (e.g. a <c>DbContext</c>) the same way a controller action would.
    /// Tests that need to resolve the consumer by type must create a scope first
    /// (<c>using var scope = host.Services.CreateScope();</c>); apps that genuinely need a
    /// singleton consumer can pre-register <typeparamref name="TConsumer"/> themselves before
    /// calling this method. All constructor parameters are resolved from the service provider;
    /// do not take <see cref="ISubscriber{TPayload, TCeiling}"/> as a constructor parameter —
    /// <see cref="ConsumerBackgroundService{TPayload, TCeiling, TConsumer}"/> owns the subscription
    /// and invokes <see cref="IMessageConsumer{TPayload, TCeiling}.HandleAsync"/> for each delivered
    /// message.
    /// </para>
    /// <para>
    /// When the consumer throws, the message is dead-lettered, unless
    /// <paramref name="configureRetry"/>, or <see cref="ConsumerRetryOptions"/> named
    /// <c>{name}/{subscriptionName}</c>, allows it more deliveries.
    /// </para>
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="name">The topic.</param>
    /// <param name="subscriptionName">The subscription.</param>
    /// <param name="configureRetry">Whether and how to retry a message the consumer throws on. By default it isn't retried.</param>
    public static IServiceCollection AddMessageConsumer<TPayload, TCeiling, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TConsumer>(
        this IServiceCollection services,
        string name,
        string subscriptionName,
        Action<ConsumerRetryOptions>? configureRetry = null)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
        where TConsumer : class, IMessageConsumer<TPayload, TCeiling>
    {
        var subscriptionKey = MessageBrokerKeys.Subscription(name, subscriptionName);
        var publisherKey = MessageBrokerKeys.Publisher<TPayload>(name);

        services.AddSubscriber<TPayload, TCeiling>(name, subscriptionName);
        AddConsumerRetry(services, subscriptionKey, configureRetry);

        // Register ChannelEscrowRegistration so ChannelTopic resolves it via
        // IEnumerable<ChannelEscrowRegistration<T>> and wires up startup recovery and shutdown
        // drain callbacks. Keyed by subscriptionKey for deduplication; also registered unkeyed
        // so DI collects all instances when resolving the enumerable.
        var escrowIsNew = !services.Any(d => d.ServiceType == typeof(ChannelEscrowRegistration<TPayload, TCeiling>) && (string?)d.ServiceKey == subscriptionKey);
        services.TryAddKeyedSingleton<ChannelEscrowRegistration<TPayload, TCeiling>>(subscriptionKey, (sp, _) =>
            new ChannelEscrowRegistration<TPayload, TCeiling>(
                name, subscriptionName, subscriptionKey,
                sp.GetRequiredKeyedService<IMessageSerializer>(publisherKey),
                sp.GetRequiredService<IOptions<MessagingOptions>>(),
                sp.GetService<IMessageEscrowStore>(),
                sp.GetRequiredService<ILogger<ChannelEscrowRegistration<TPayload, TCeiling>>>()));
        if (escrowIsNew)
        {
            services.AddSingleton<ChannelEscrowRegistration<TPayload, TCeiling>>(sp =>
                sp.GetRequiredKeyedService<ChannelEscrowRegistration<TPayload, TCeiling>>(subscriptionKey));
        }

        // TConsumer is scoped so each message is handled in its own DI scope, letting the handler
        // inject scoped dependencies (e.g. a DbContext) the same way a controller action would.
        // TryAddScoped respects a prior registration, so a consumer app that genuinely needs a
        // singleton can pre-register TConsumer themselves.
        services.TryAddScoped<TConsumer>();

        // Register one ConsumerBackgroundService per (TConsumer, subscriptionKey) pair.
        // TryAddKeyedSingleton deduplicates by (ServiceType, ServiceKey), so the same
        // (TConsumer, subscriptionKey) pair is idempotent, while the same consumer class on a
        // different subscription gets its own keyed instance and its own IHostedService forward.
        var consumerIsNew = !services.Any(d =>
            d.ServiceType == typeof(ConsumerBackgroundService<TPayload, TCeiling, TConsumer>) &&
            (string?)d.ServiceKey == subscriptionKey);
        services.TryAddKeyedSingleton<ConsumerBackgroundService<TPayload, TCeiling, TConsumer>>(subscriptionKey, (sp, _) =>
            new ConsumerBackgroundService<TPayload, TCeiling, TConsumer>(
                sp.GetRequiredService<IServiceScopeFactory>(),
                sp.GetRequiredKeyedService<ISubscriber<TPayload, TCeiling>>(subscriptionKey),
                sp.GetRequiredService<ILogger<ConsumerBackgroundService<TPayload, TCeiling, TConsumer>>>(),
                subscriptionKey,
                sp.GetRequiredService<IOptionsMonitor<ConsumerRetryOptions>>(),
                sp.GetRequiredService<SubscriptionReadiness>(),
                sp.GetRequiredService<TopologyGate>()));
        AddSubscriptionHealthCheck(services);
        if (consumerIsNew)
        {
            services.AddSingleton<IHostedService>(sp =>
                sp.GetRequiredKeyedService<ConsumerBackgroundService<TPayload, TCeiling, TConsumer>>(subscriptionKey));
        }

        services.AddSingleton(new ChannelConsumerDescriptor(typeof(TPayload), subscriptionKey));
        // The validator is registered here (not in AddSubscriber) so it only activates when the app
        // has opted into the MessageConsumer framework. Raw AddSubscriber usage (tests, out-of-process
        // consumers on ASB/Rabbit) is not subject to this enforcement.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, ChannelConsumerValidationService>());
        return services;
    }

    /// <summary>
    /// Registers a keyed <see cref="Publisher{TPayload, TCeiling}"/> that sends commands of family
    /// <typeparamref name="TPayload"/> to the command queue <paramref name="queueName"/>, which the
    /// receiving service owns. Send exactly as with a topic publisher:
    /// <c>Publish(...).SendAsync(...)</c>. The service key is <c>"{queue}#{WireName}"</c>, from
    /// <see cref="MessageBrokerKeys.Publisher{TPayload}(string)"/>.
    /// </summary>
    /// <remarks>
    /// Unlike an event, a command no queue receives is an error: <c>SendAsync</c> throws
    /// <see cref="BrokerUnavailableException"/> if the receiver's queue doesn't exist.
    /// </remarks>
    public static IServiceCollection AddCommandSender<TPayload, TCeiling>(this IServiceCollection services, string queueName)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
        => AddCommandSenderCore<TPayload, TCeiling>(services, queueName, MessageBrokerKeys.Publisher<TPayload>(queueName));

    /// <summary>
    /// As <see cref="AddCommandSender{TPayload, TCeiling}"/>, under
    /// <see cref="MessageBrokerKeys.DirectPublisher{TPayload}"/>'s key. For an outbox, which registers its
    /// own publisher under the usual key.
    /// </summary>
    public static IServiceCollection AddDirectCommandSender<TPayload, TCeiling>(this IServiceCollection services, string queueName)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
        => AddCommandSenderCore<TPayload, TCeiling>(services, queueName, MessageBrokerKeys.DirectPublisher<TPayload>(queueName));

    private static IServiceCollection AddCommandSenderCore<TPayload, TCeiling>(IServiceCollection services, string queueName, string serviceKey)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
    {
        ChainValidator<TPayload, TCeiling>.ThrowIfInvalid();
        ClaimTopicFamily<TPayload>(services, queueName);
        AddBrokerInfrastructure(services);
        AddFamilySerializer<TPayload>(services, queueName);
        AddChannelCommandQueue(services, queueName);

        var key = MessageBrokerKeys.Publisher<TPayload>(queueName);
        services.TryAddKeyedSingleton<Publisher<TPayload, TCeiling>>(serviceKey, (sp, _) =>
        {
            var options = sp.GetRequiredService<IOptions<MessagingOptions>>().Value;
            var serializer = sp.GetRequiredKeyedService<IMessageSerializer>(key);
            var metrics = sp.GetRequiredService<MessageBrokerMetrics>();
            if (options.UsesAzureServiceBus)
            {
                // A ServiceBusSender sends to a queue exactly as to a topic.
                return new AzureServiceBusPublisher<TPayload, TCeiling>(sp.GetRequiredService<AzureServiceBusConnection>().Client, queueName, serializer, metrics);
            }
            if (!string.IsNullOrEmpty(options.RabbitUri))
            {
                return new RabbitPublisher<TPayload, TCeiling>(sp.GetRequiredService<RabbitConnection>(),
                    exchangeName: queueName, routingKey: queueName, mandatory: true, serializer, metrics);
            }
            return new ChannelCommandSender<TPayload, TCeiling>(sp.GetRequiredKeyedService<ChannelCommandQueue>(queueName), queueName, serializer, metrics);
        });

        MessagingRequirements.DeclareCommandSend(services, queueName, TPayload.WireName);
        return services;
    }

    /// <summary>
    /// Registers <typeparamref name="TConsumer"/> to handle commands of family
    /// <typeparamref name="TPayload"/> arriving on this service's command queue
    /// <paramref name="queueName"/>.
    /// </summary>
    /// <remarks>
    /// Register one consumer per command family the queue accepts; a command whose family has no
    /// consumer here is dead-lettered. As with <see cref="AddMessageConsumer{TPayload, TCeiling, TConsumer}"/>,
    /// <typeparamref name="TConsumer"/> is resolved from a fresh scope per command and the framework
    /// settles the envelope. Retry settings, from <paramref name="configureRetry"/> or
    /// <see cref="ConsumerRetryOptions"/> named after the queue, belong to the queue and are shared by
    /// every family on it.
    /// </remarks>
    /// <param name="services">The service collection.</param>
    /// <param name="queueName">The command queue.</param>
    /// <param name="configureRetry">Whether and how to retry a command the consumer throws on. By default it isn't retried.</param>
    public static IServiceCollection AddCommandConsumer<TPayload, TCeiling, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TConsumer>(
        this IServiceCollection services,
        string queueName,
        Action<ConsumerRetryOptions>? configureRetry = null)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
        where TConsumer : class, IMessageConsumer<TPayload, TCeiling>
    {
        ChainValidator<TPayload, TCeiling>.ThrowIfInvalid();
        ClaimTopicFamily<TPayload>(services, queueName);
        if (!ClaimCommandConsumer<TPayload, TConsumer>(services, queueName))
        {
            return services;
        }

        AddBrokerInfrastructure(services);
        AddFamilySerializer<TPayload>(services, queueName);
        AddChannelCommandQueue(services, queueName);
        AddConsumerRetry(services, queueName, configureRetry);

        services.TryAddScoped<TConsumer>();
        var key = MessageBrokerKeys.Publisher<TPayload>(queueName);
        services.AddSingleton<ICommandFamilyHandler>(sp => new CommandFamilyHandler<TPayload, TCeiling, TConsumer>(
            queueName,
            sp.GetRequiredKeyedService<IMessageSerializer>(key),
            sp.GetRequiredService<IServiceScopeFactory>(),
            sp.GetRequiredService<MessageBrokerMetrics>(),
            sp.GetRequiredService<IOptionsMonitor<ConsumerRetryOptions>>()));

        var marker = new CommandQueueServiceMarker(queueName);
        if (!services.Any(d => d.ServiceType == typeof(CommandQueueServiceMarker) && marker.Equals(d.ImplementationInstance)))
        {
            services.AddSingleton(marker);
            services.AddKeyedSingleton<CommandQueueService>(queueName, (sp, _) =>
            {
                var options = sp.GetRequiredService<IOptions<MessagingOptions>>().Value;
                IMessageReceiver receiver;
                if (options.UsesAzureServiceBus)
                {
                    receiver = new AzureServiceBusReceiver(
                        sp.GetRequiredService<AzureServiceBusConnection>(), queueName, subscriptionName: null, options.MaxLockRenewalDuration);
                }
                else if (!string.IsNullOrEmpty(options.RabbitUri))
                {
                    receiver = new RabbitQueueReceiver(sp.GetRequiredService<RabbitConnection>(), queueName, queueName);
                }
                else
                {
                    receiver = sp.GetRequiredKeyedService<ChannelCommandQueue>(queueName);
                }

                return new CommandQueueService(queueName, receiver, sp.GetServices<ICommandFamilyHandler>(),
                    sp.GetRequiredService<ILogger<CommandQueueService>>(), sp.GetRequiredService<SubscriptionReadiness>(),
                    sp.GetRequiredService<TopologyGate>());
            });
            services.AddSingleton<IHostedService>(sp => sp.GetRequiredKeyedService<CommandQueueService>(queueName));
            AddSubscriptionHealthCheck(services);
        }

        MessagingRequirements.DeclareCommandConsumer(services, queueName, TPayload.WireName);
        return services;
    }

    private static void AddSubscriptionHealthCheck(IServiceCollection services)
    {
        services.TryAddSingleton<SubscriptionReadiness>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<HealthCheckServiceOptions>, SubscriptionHealthCheckRegistration>());
    }

    // Sentinel registered in DI so each command queue gets one CommandQueueService.
    private sealed record CommandQueueServiceMarker(string QueueName);

    // Sentinel binding a (queue, family) pair to the one consumer type that handles it.
    private sealed record CommandConsumerClaim(string QueueName, string FamilyWireName, Type ConsumerType);

    // Returns false when the same consumer is already registered for this family on this queue (a
    // repeat registration, which is a no-op), and throws when a different consumer already is.
    private static bool ClaimCommandConsumer<TPayload, TConsumer>(IServiceCollection services, string queueName)
        where TPayload : IPayloadWireName<TPayload>
    {
        foreach (var descriptor in services)
        {
            if (descriptor.ImplementationInstance is not CommandConsumerClaim claim)
            {
                continue;
            }

            if (claim.QueueName != queueName || claim.FamilyWireName != TPayload.WireName)
            {
                continue;
            }

            if (claim.ConsumerType == typeof(TConsumer))
            {
                return false;
            }

            throw new InvalidOperationException(
                $"Command family '{TPayload.WireName}' on queue '{queueName}' is already consumed by " +
                $"'{claim.ConsumerType.Name}'. Cannot also register '{typeof(TConsumer).Name}'. " +
                "Each command family on a queue has exactly one consumer.");
        }
        services.AddSingleton(new CommandConsumerClaim(queueName, TPayload.WireName, typeof(TConsumer)));
        return true;
    }

    private static void AddConsumerRetry(IServiceCollection services, string name, Action<ConsumerRetryOptions>? configure)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<ConsumerRetryOptions>, ConsumerRetryOptionsValidator>());
        var options = services.AddOptions<ConsumerRetryOptions>(name).ValidateOnStart();
        if (configure is not null)
        {
            options.Configure(configure);
        }
    }

    private static void AddBrokerInfrastructure(IServiceCollection services)
    {
        services.AddOptions();
        services.TryAddSingleton<MessageBrokerMetrics>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MessagingOptions>, MessagingOptionsValidator>());
        services.AddOptions<MessagingOptions>().ValidateOnStart();
        AddRabbitInfrastructure(services);
        AddAzureServiceBusInfrastructure(services);
        services.AddBitwardenEnvironment();
        services.TryAddSingleton<TopologyGate>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, TopologyStartupService>(sp => new TopologyStartupService(
            sp.GetRequiredService<IOptions<MessagingOptions>>(),
            sp.GetRequiredService<IOptions<InfrastructureOptions>>(),
            sp.GetRequiredService<TopologyGate>(),
            CreateBrokerTopology(sp),
            sp.GetRequiredService<IHostApplicationLifetime>(),
            sp.GetRequiredService<ILogger<TopologyStartupService>>())));
    }

    private static IBrokerTopology? CreateBrokerTopology(IServiceProvider services)
    {
        var options = services.GetRequiredService<IOptions<MessagingOptions>>();
        if (options.Value.UsesAzureServiceBus)
        {
            return new AzureServiceBusTopology(new(services.GetRequiredService<AzureServiceBusConnection>), options);
        }

        return string.IsNullOrEmpty(options.Value.RabbitUri)
            ? null
            : new RabbitTopology(services.GetRequiredService<RabbitConnection>(), options);
    }

    /// <summary>
    /// Registers the <see cref="IMessageSerializer"/> for messages of type
    /// <typeparamref name="TPayload"/> to <paramref name="destinationName"/>, under
    /// <see cref="MessageBrokerKeys.Publisher{TPayload}"/>'s key. Publishers and command senders register
    /// their own; this is for a destination without one, such as a message an outbox handles in process.
    /// </summary>
    /// <exception cref="AggregateException"><typeparamref name="TPayload"/>'s variants don't form a valid chain.</exception>
    public static IServiceCollection AddMessageSerializer<TPayload, TCeiling>(this IServiceCollection services, string destinationName)
        where TPayload : PayloadCeiling<TPayload, TCeiling>, IPayloadVariants<TPayload>, IPayloadWireName<TPayload>
        where TCeiling : Payload<TPayload>.ICeiling
    {
        ChainValidator<TPayload, TCeiling>.ThrowIfInvalid();
        services.AddOptions();
        AddFamilySerializer<TPayload>(services, destinationName);
        return services;
    }

    // One serializer per destination and family; MessageBrokerSerializerOptions stays scoped by
    // destination name.
    private static void AddFamilySerializer<TPayload>(IServiceCollection services, string destinationName)
        where TPayload : IPayloadWireName<TPayload>
    {
        services.TryAddKeyedSingleton<IMessageSerializer>(MessageBrokerKeys.Publisher<TPayload>(destinationName), (sp, _) =>
            new SystemTextJsonMessageSerializer(
                sp.GetRequiredService<IOptionsMonitor<MessageBrokerSerializerOptions>>(), destinationName));
    }

    private static void AddChannelCommandQueue(IServiceCollection services, string queueName)
    {
        services.TryAddKeyedSingleton<ChannelCommandQueue>(queueName, (sp, _) =>
            new ChannelCommandQueue(
                queueName,
                sp.GetRequiredService<IOptions<MessagingOptions>>().Value.MaxDeliveryCount,
                sp.GetRequiredService<ILogger<ChannelCommandQueue>>()));
    }

    // Sentinel registered in DI to prevent duplicate IHostedService entries for the same ChannelTopic.
    private sealed record ChannelTopicLifetimeMarker(Type MessageType, string TopicName);

    // Sentinel binding a (topic, family wire name) pair to the CLR payload type that owns it.
    // A topic can carry multiple families, but each family's wire name must identify exactly one
    // payload shape — two publishers stamping the same routing key on different payloads would
    // silently misroute at the subscriber.
    private sealed record TopicFamilyClaim(string TopicName, string FamilyWireName, Type PayloadType);

    // Sentinel binding a (topic, subscription) pair to the CLR payload type that reads it. Each
    // subscription is operationally single-family (the broker binding or filter narrows it to
    // one wire name), so registering a second TPayload against the same subscription would
    // deliver one broker queue into two incompatible decoders.
    private sealed record TopicSubscriptionClaim(string TopicName, string SubscriptionName, Type PayloadType);

    private static void ClaimTopicFamily<TPayload>(IServiceCollection services, string name)
        where TPayload : IPayloadWireName<TPayload>
    {
        var wireName = TPayload.WireName;
        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType != typeof(TopicFamilyClaim))
            {
                continue;
            }

            if (descriptor.ImplementationInstance is not TopicFamilyClaim claim)
            {
                continue;
            }

            if (claim.TopicName != name || claim.FamilyWireName != wireName)
            {
                continue;
            }

            if (claim.PayloadType == typeof(TPayload))
            {
                return;
            }

            throw new InvalidOperationException(
                $"Topic '{name}' already has family wire name '{wireName}' claimed by payload " +
                $"'{claim.PayloadType.Name}'. Cannot also claim it for '{typeof(TPayload).Name}'. " +
                "Each family wire name must identify exactly one payload shape within a topic.");
        }
        services.AddSingleton(new TopicFamilyClaim(name, wireName, typeof(TPayload)));
    }

    private static void ClaimTopicSubscription<TPayload>(IServiceCollection services, string name, string subscriptionName)
    {
        foreach (var descriptor in services)
        {
            if (descriptor.ServiceType != typeof(TopicSubscriptionClaim))
            {
                continue;
            }

            if (descriptor.ImplementationInstance is not TopicSubscriptionClaim claim)
            {
                continue;
            }

            if (claim.TopicName != name || claim.SubscriptionName != subscriptionName)
            {
                continue;
            }

            if (claim.PayloadType == typeof(TPayload))
            {
                return;
            }

            throw new InvalidOperationException(
                $"Subscription '{subscriptionName}' on topic '{name}' is already registered for " +
                $"payload '{claim.PayloadType.Name}'. Cannot also register it for " +
                $"'{typeof(TPayload).Name}'. Each subscription receives exactly one payload family " +
                "— the broker binding picks which family reaches it.");
        }
        services.AddSingleton(new TopicSubscriptionClaim(name, subscriptionName, typeof(TPayload)));
    }

    private static void AddRabbitInfrastructure(IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(RabbitConnection)))
        {
            return;
        }

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IConfigureOptions<RabbitTls>, ConfigureRabbitTls>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MessagingOptions>, RabbitTlsValidator>());
        services.AddSingleton<RabbitConnection>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<RabbitConnection>());
    }

    private static void AddAzureServiceBusInfrastructure(IServiceCollection services)
    {
        services.TryAddSingleton<AzureServiceBusConnection>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<MessagingOptions>, MessagingCredentialValidator>());
    }
}

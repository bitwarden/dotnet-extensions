using Azure.Messaging.ServiceBus.Administration;
using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

// The Azure Service Bus emulator has no management endpoint (see AzureServiceBusFixture), so provisioning
// can't run against it; these check the settings it creates entities with, which match the cloud's template.
public class AzureServiceBusTopologyTests
{
    [Fact]
    public void TopicsDetectDuplicatesForTenMinutes()
    {
        var options = AzureServiceBusTopology.TopicOptions("user.events");

        Assert.Equal("user.events", options.Name);
        Assert.True(options.RequiresDuplicateDetection);
        Assert.Equal(TimeSpan.FromMinutes(10), options.DuplicateDetectionHistoryTimeWindow);
    }

    [Fact]
    public void SubscriptionsAndQueuesTakeTheDeliveryLimitAndDeadLetter()
    {
        var subscription = AzureServiceBusTopology.SubscriptionOptions("user.events", "vault", 7);
        var queue = AzureServiceBusTopology.QueueOptions("vault.commands", 7);

        Assert.Equal(("user.events", "vault"), (subscription.TopicName, subscription.SubscriptionName));
        Assert.Equal(7, subscription.MaxDeliveryCount);
        Assert.Equal(TimeSpan.FromMinutes(1), subscription.LockDuration);
        Assert.True(subscription.DeadLetteringOnMessageExpiration);
        Assert.True(subscription.EnableDeadLetteringOnFilterEvaluationExceptions);
        Assert.Equal("vault.commands", queue.Name);
        Assert.Equal(7, queue.MaxDeliveryCount);
        Assert.Equal(TimeSpan.FromMinutes(1), queue.LockDuration);
        Assert.True(queue.DeadLetteringOnMessageExpiration);
        Assert.True(queue.RequiresDuplicateDetection);
        Assert.Equal(TimeSpan.FromMinutes(10), queue.DuplicateDetectionHistoryTimeWindow);
    }

    [Fact]
    public void ARuleAdmitsItsOwnFamilyAlone()
    {
        RuleFilter[] filters = [AzureServiceBusTopology.FamilyFilter("user.created"), new SqlRuleFilter("1 = 0")];

        Assert.True(AzureServiceBusTopology.Admits(filters, "user.created"));
        Assert.False(AzureServiceBusTopology.Admits(filters, "user.deleted"));
    }

    [Fact]
    public void AnUnchangedDefaultRuleAdmitsEveryFamily()
    {
        Assert.True(AzureServiceBusTopology.Admits([new TrueRuleFilter()], "user.created"));
    }

    [Fact]
    public void ACorrelationFilterOnAnotherPropertyTooDoesNotCount()
    {
        var filter = AzureServiceBusTopology.FamilyFilter("user.created");
        filter.ApplicationProperties["other"] = "value";

        Assert.False(AzureServiceBusTopology.Admits([filter], "user.created"));
    }

    [Fact]
    public void ACorrelationFilterThatAlsoMatchesTheSubjectDoesNotCount()
    {
        var filter = AzureServiceBusTopology.FamilyFilter("user.created");
        filter.Subject = "something";

        Assert.False(AzureServiceBusTopology.Admits([filter], "user.created"));
    }

    [Fact]
    public void TheFamilyFilterMatchesThePayloadFamilyPropertyAndNothingElse()
    {
        Assert.Equal(
            new CorrelationRuleFilter { ApplicationProperties = { ["x-bw-payload-family"] = "user.deleted" } },
            AzureServiceBusTopology.FamilyFilter("user.deleted"));
    }
}

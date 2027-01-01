namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class MariaDbOutboxTests(MariaDbOutboxFixture fixture)
    : OutboxEngineTests(fixture), IClassFixture<MariaDbOutboxFixture>;

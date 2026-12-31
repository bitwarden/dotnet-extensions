namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class MySqlOutboxTests(MySqlOutboxFixture fixture)
    : OutboxEngineTests(fixture), IClassFixture<MySqlOutboxFixture>;

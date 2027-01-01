namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class PostgreSqlOutboxTests(PostgreSqlOutboxFixture fixture)
    : OutboxEngineTests(fixture), IClassFixture<PostgreSqlOutboxFixture>;

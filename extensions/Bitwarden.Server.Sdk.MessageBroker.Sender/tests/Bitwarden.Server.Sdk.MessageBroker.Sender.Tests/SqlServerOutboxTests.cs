namespace Bitwarden.Server.Sdk.MessageBroker.Sender.Tests;

public sealed class SqlServerOutboxTests(SqlServerOutboxFixture fixture)
    : OutboxEngineTests(fixture), IClassFixture<SqlServerOutboxFixture>;

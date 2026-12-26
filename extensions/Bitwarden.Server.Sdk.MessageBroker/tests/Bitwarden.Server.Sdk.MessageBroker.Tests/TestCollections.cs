namespace Bitwarden.Server.Sdk.MessageBroker.Tests;

// One collection, so an ActivityListener doesn't record activities from tests running in parallel.
[CollectionDefinition("InMemory")]
public class InMemoryCollection { }

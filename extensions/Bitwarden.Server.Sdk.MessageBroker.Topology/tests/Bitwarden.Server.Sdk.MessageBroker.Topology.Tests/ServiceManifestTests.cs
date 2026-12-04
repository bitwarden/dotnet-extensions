namespace Bitwarden.Server.Sdk.MessageBroker.Topology.Tests;

public class ServiceManifestTests
{
    [Fact]
    public void ReadsAManifestsJson()
    {
        const string Json = """
            {
              "schemaVersion": 1,
              "selfHosted": false,
              "selfHostFlavor": null,
              "environment": "Production",
              "requirements": {
                "messaging-publish": [ { "topic": "identity.events", "family": "user.deleted" } ],
                "messaging-topic": [ { "topic": "identity.events" } ],
                "something-else": [ { "name": "ignored" } ]
              }
            }
            """;

        var topology = BrokerTopology.Collect([ServiceManifest.Parse("identity", Json)]);

        Assert.Equal(["user.deleted"], Assert.Single(topology.Topics).Families);
    }

    [Theory]
    [ClassData(typeof(NotAManifest))]
    public void RefusesWhatIsNotAManifest(string json, string expected)
    {
        var refused = Assert.Throws<FormatException>(() => ServiceManifest.Parse("identity", json));

        Assert.Equal(expected, refused.Message);
    }

    /// <summary>
    /// One case for each way <see cref="ServiceManifest.Parse"/> refuses JSON, with the message it gives.
    /// </summary>
    public sealed class NotAManifest : TheoryData<string, string>
    {
        public NotAManifest()
        {
            Add(new TheoryDataRow<string, string>(
                """[]""",
                "identity's manifest isn't a JSON object.")
            { TestDisplayName = "Not a JSON object" });
            Add(new TheoryDataRow<string, string>(
                """{ "schemaVersion": 2, "requirements": {} }""",
                "identity's manifest isn't schema version 1.")
            { TestDisplayName = "Another schema version" });
            Add(new TheoryDataRow<string, string>(
                """{ "requirements": {} }""",
                "identity's manifest isn't schema version 1.")
            { TestDisplayName = "No schema version" });
            Add(new TheoryDataRow<string, string>(
                """{ "schemaVersion": 1, "requirements": { "messaging-topic": {} } }""",
                "identity's messaging-topic requirements must be a JSON array.")
            { TestDisplayName = "Requirements that aren't an array" });
            Add(new TheoryDataRow<string, string>(
                """{ "schemaVersion": 1, "requirements": { "messaging-topic": [ "identity.events" ] } }""",
                "identity's messaging-topic requirements must be JSON objects.")
            { TestDisplayName = "A requirement that isn't an object" });
        }
    }

    [Fact]
    public void RefusesARequirementMissingAProperty()
    {
        var manifest = ServiceManifest.Parse("identity", """{ "schemaVersion": 1, "requirements": { "messaging-topic": [ {} ] } }""");

        var refused = Assert.Throws<FormatException>(() => BrokerTopology.Collect([manifest]));
        Assert.Equal("identity's messaging-topic requirement {} has no topic.", refused.Message);
    }
}

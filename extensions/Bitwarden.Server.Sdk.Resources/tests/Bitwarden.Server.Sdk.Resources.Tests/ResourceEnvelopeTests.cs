using System.Text.Json.Nodes;

namespace Bitwarden.Server.Sdk.Resources.Tests;

/// <summary>
/// The envelope always carries <c>attributes</c>, which the published schema requires, and only
/// <c>id</c> and <c>type</c> are read from outside it. A resource must declare its expected type.
/// </summary>
public sealed class ResourceEnvelopeTests
{
    [Fact]
    public void Sparse_NoAskedForAttributeSet_KeepsAnEmptyAttributesObject()
    {
        var enveloped = ResourceEnvelope.Envelope(new JsonObject { ["id"] = "1", ["type"] = "probe", ["note"] = "n" });

        var actual = ResourceEnvelope.Sparse(enveloped, new HashSet<string> { "other" });

        var attributes = Assert.IsType<JsonObject>(actual["attributes"]);
        Assert.Empty(attributes);
    }

    [Fact]
    public void Sparse_AnAskedForAttribute_KeptAndTheRestDropped()
    {
        var enveloped = ResourceEnvelope.Envelope(new JsonObject { ["id"] = "1", ["type"] = "probe", ["note"] = "n", ["size"] = 3 });

        var actual = ResourceEnvelope.Sparse(enveloped, new HashSet<string> { "note" });

        var attributes = Assert.IsType<JsonObject>(actual["attributes"]);
        Assert.Equal(["note"], attributes.Select(pair => pair.Key));
    }

    [Fact]
    public void Sparse_NoFieldsAsked_KeepsEveryAttribute()
    {
        var enveloped = ResourceEnvelope.Envelope(new JsonObject { ["id"] = "1", ["type"] = "probe", ["note"] = "n", ["size"] = 3 });

        var actual = ResourceEnvelope.Sparse(enveloped, fields: null);

        var attributes = Assert.IsType<JsonObject>(actual["attributes"]);
        Assert.Equal(["note", "size"], attributes.Select(pair => pair.Key));
    }

    [Fact]
    public void Envelope_NullIdAndNoAttributes_TypeThenEmptyAttributes()
    {
        var actual = ResourceEnvelope.Envelope(new JsonObject { ["id"] = null, ["type"] = "probe" });

        Assert.Equal(["type", "attributes"], actual.Select(pair => pair.Key));
        Assert.Empty(Assert.IsType<JsonObject>(actual["attributes"]));
    }

    [Fact]
    public void RequireType_TheExpectedType_Accepted() =>
        ResourceEnvelope.RequireType(new JsonObject { ["type"] = "probe" }, "probe", "/data");

    public static TheoryData<JsonObject, string> RefusedTypes() => new()
    {
        { new JsonObject(), "A resource must declare \"type\": \"probe\"." },
        { new JsonObject { ["type"] = null }, "A resource must declare \"type\": \"probe\"." },
        { new JsonObject { ["type"] = 7 }, "A resource must declare \"type\": \"probe\"." },
        { new JsonObject { ["type"] = "widget" }, "A resource of type \"probe\" was expected, but \"widget\" was declared." },
        { new JsonObject { ["type"] = "Probe" }, "A resource of type \"probe\" was expected, but \"Probe\" was declared." },
    };

    [Theory]
    [MemberData(nameof(RefusedTypes))]
    public void RequireType_AMissingOrWrongType_RefusedAtItsPointer(JsonObject resource, string message)
    {
        var exception = Assert.Throws<ResourceContractException>(() => ResourceEnvelope.RequireType(resource, "probe", "/data"));

        Assert.Equal(message, exception.Message);
        Assert.Equal("/data/type", exception.Pointer);
    }

    // A member beside attributes would otherwise reach the resource without the cleaning binding
    // gives attributes, a read-only one included.
    [Theory]
    [InlineData("createdBy")]
    [InlineData("CreatedBy")]
    [InlineData("ID")]
    [InlineData("Type")]
    [InlineData("name")]
    public void Flatten_AMemberBesideAttributes_Dropped(string member)
    {
        var enveloped = new JsonObject
        {
            ["id"] = "1",
            ["type"] = "probe",
            [member] = "x",
            ["attributes"] = new JsonObject { ["note"] = "n" },
        };

        var actual = ResourceEnvelope.Flatten(enveloped);

        Assert.Equal(["note", "id", "type"], actual.Select(pair => pair.Key));
        Assert.Equal("1", actual["id"]!.GetValue<string>());
        Assert.Equal("probe", actual["type"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("id")]
    [InlineData("ID")]
    [InlineData("type")]
    public void Flatten_AnIdentityInsideAttributes_Dropped(string member)
    {
        var enveloped = new JsonObject
        {
            ["type"] = "probe",
            ["attributes"] = new JsonObject { [member] = "x", ["note"] = "n" },
        };

        var actual = ResourceEnvelope.Flatten(enveloped);

        Assert.Equal(["note", "type"], actual.Select(pair => pair.Key));
        Assert.Equal("probe", actual["type"]!.GetValue<string>());
    }
}

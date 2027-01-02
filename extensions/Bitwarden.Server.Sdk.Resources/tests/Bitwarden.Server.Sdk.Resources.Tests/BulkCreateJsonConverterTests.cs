using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Bitwarden.Server.Sdk.Resources.Querying;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class BulkCreateJsonConverterTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new ResourceDocumentJsonConverterFactory() },
    };

    [Fact]
    public void Read_NotAnObject_Refused()
    {
        var actual = Assert.Throws<JsonException>(() => Read("[]"));

        Assert.Equal("A resource collection document must be a JSON object.", actual.Message);
    }

    [Fact]
    public void Read_Items_FlattenedWithLocalIdsInItemOrder()
    {
        var actual = Read(
            """{"data":[{"type":"widget","lid":"one","attributes":{"name":"a"}},{"type":"widget","attributes":{"name":"b"}}]}""");

        Assert.Equal([new Widget { Name = "a" }, new Widget { Name = "b" }], actual.Data);
        Assert.Equal(["one", null], actual.LocalIds);
    }

    [Fact]
    public void Read_LocalIdsDifferingOnlyInCase_AreTwoLocalIds()
    {
        var actual = Read(
            """{"data":[{"type":"widget","lid":"x","attributes":{}},{"type":"widget","lid":"X","attributes":{}}]}""");

        Assert.Equal(["x", "X"], actual.LocalIds);
    }

    [Fact]
    public void Read_TwoItemsSharingALocalId_RefusedAtTheSecond()
    {
        var actual = Assert.Throws<ResourceContractException>(() => Read(
            """{"data":[{"type":"widget","lid":"x","attributes":{}},{"type":"widget","attributes":{}},{"type":"widget","lid":"x","attributes":{}}]}"""));

        Assert.Equal("/data/2/lid", actual.Pointer);
        Assert.Equal("Two items carry the same \"lid\". Each item's local identifier must be its own.", actual.Message);
    }

    [Theory]
    [InlineData("7")]
    [InlineData("\"\"")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[\"x\"]")]
    public void Read_ALocalIdThatIsNotANonEmptyString_Refused(string lid)
    {
        var actual = Assert.Throws<ResourceContractException>(() => Read(
            $$$$"""{"data":[{"type":"widget","attributes":{}},{"type":"widget","lid":{{{{lid}}}},"attributes":{}}]}"""));

        Assert.Equal("/data/1/lid", actual.Pointer);
        Assert.Equal("A \"lid\" is a non-empty string the caller chooses.", actual.Message);
    }

    // A read-only attribute is the server's to set, on every item as on a single create.
    [Fact]
    public void Read_ReadOnlyAndUnknownAttributes_Dropped()
    {
        var actual = Read(
            """{"data":[{"type":"widget","attributes":{"name":"a","createdBy":"x","createdAt":"2024-01-01T00:00:00Z","retired":"r"}}]}""");

        Assert.Equal([new Widget { Name = "a" }], actual.Data);
    }

    [Theory]
    [InlineData("createdBy")]
    [InlineData("CreatedBy")]
    public void Read_AMemberBesideAttributes_Dropped(string member)
    {
        var actual = Read(
            $$"""{"data":[{"type":"widget","lid":"one","{{member}}":"x","attributes":{"name":"a"} }]}""");

        Assert.Equal([new Widget { Name = "a" }], actual.Data);
        Assert.Equal(["one"], actual.LocalIds);
    }

    [Fact]
    public void Read_RepeatedLocalId_Refused()
    {
        var actual = Assert.Throws<JsonException>(() => Read(
            """{"data":[{"type":"widget","lid":"a","lid":"b","attributes":{}}]}"""));

        Assert.Equal(
            "A resource collection document must not repeat a member's name or hold text that is not valid Unicode.",
            actual.Message);
    }

    [Theory]
    [ClassData(typeof(BulkBodiesWithoutResources))]
    public void Read_DataThatIsNotAListOfResources_Refused(string json, string pointer, string message)
    {
        var actual = Assert.Throws<ResourceContractException>(() => Read(json));

        Assert.Equal(pointer, actual.Pointer);
        Assert.Equal(message, actual.Message);
    }

    [Fact]
    public void Read_StringsTrimmedAndBlankOnesDropped()
    {
        var actual = Read("""{"data":[{"type":"widget","attributes":{"name":"  a  ","note":"  "}}]}""");

        Assert.Equal([new Widget { Name = "a" }], actual.Data);
    }

    [Fact]
    public void Write_EnvelopedWithoutLocalIds()
    {
        var request = new BulkCreate<Widget> { Data = [new Widget { Name = "a" }] };
        request.LocalIds = ["one"];

        Assert.Equal(
            """{"data":[{"type":"widget","attributes":{"name":"a"}}]}""",
            JsonSerializer.Serialize(request, Options));
    }

    [Fact]
    public void Read_ItemWithoutARequiredAttribute_RefusedAtTheAttribute()
    {
        var actual = Assert.Throws<ResourceContractException>(() => JsonSerializer.Deserialize<BulkCreate<Sprocket>>(
            """{"data":[{"type":"sprocket","attributes":{"name":"a"}},{"type":"sprocket","attributes":{"note":"b"}}]}""",
            Options));

        Assert.Equal("/data/1/attributes/name", actual.Pointer);
        Assert.Equal("The 'name' field is required.", actual.Message);
    }

    [Fact]
    public void Read_ItemHoldingAValueOfTheWrongType_RefusedAtTheAttribute()
    {
        var actual = Assert.Throws<ResourceContractException>(() => JsonSerializer.Deserialize<BulkCreate<Sprocket>>(
            """{"data":[{"type":"sprocket","attributes":{"name":"a"}},{"type":"sprocket","attributes":{"name":7}}]}""",
            Options));

        Assert.Equal("/data/1/attributes/name", actual.Pointer);
        Assert.Equal("The 'name' field must be a string.", actual.Message);
    }

    [Fact]
    public void Read_ItemHoldingAnUnrecognizedValue_RefusedAtTheValue()
    {
        var actual = Assert.Throws<ResourceContractException>(() => JsonSerializer.Deserialize<BulkCreate<Sprocket>>(
            """{"data":[{"type":"sprocket","attributes":{"name":"a"}},{"type":"sprocket","attributes":{"name":"b","finishes":["MATTE","SHINY"]}}]}""",
            Options));

        Assert.Equal("/data/1/attributes/finishes/1", actual.Pointer);
        Assert.Equal("The 'finishes' field must be one of: MATTE, GLOSS.", actual.Message);
    }

    [Fact]
    public void Read_ItemWhoseNestedObjectLacksARequiredMember_RefusedAtTheMember()
    {
        var actual = Assert.Throws<ResourceContractException>(() => JsonSerializer.Deserialize<BulkCreate<Sprocket>>(
            """{"data":[{"type":"sprocket","attributes":{"name":"a"}},{"type":"sprocket","attributes":{"name":"b","fitting":{}}}]}""",
            Options));

        Assert.Equal("/data/1/attributes/fitting/size", actual.Pointer);
        Assert.Equal("The 'size' field is required.", actual.Message);
    }

    [Fact]
    public void Read_ItemHoldingANullCharacter_RefusedAtTheAttribute()
    {
        var actual = Assert.Throws<ResourceContractException>(() => Read(
            """{"data":[{"type":"widget","attributes":{"name":"a"}},{"type":"widget","attributes":{"name":"b\u0000"}}]}"""));

        Assert.Equal("/data/1/attributes/name", actual.Pointer);
        Assert.Equal("The 'name' field must not contain a null character.", actual.Message);
    }

    [Fact]
    public void Read_ItemWithManyUnknownAttributes_CleanedInLinearTime()
    {
        var unknown = string.Join(",", Enumerable.Range(0, 200_000).Select(number => $"\"u{number}\":1"));
        var body = """{"data":[{"type":"widget","attributes":{"name":"a",""" + unknown + "}}]}";
        var watch = Stopwatch.StartNew();

        var actual = Read(body);

        Assert.Equal([new Widget { Name = "a" }], actual.Data);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"Took {watch.Elapsed.TotalSeconds:F1}s.");
    }

    // A member's name is matched in any casing, so one read-only member can be sent once per casing.
    [Fact]
    public void Read_NestedObjectWithManyReadOnlyMembers_CleanedInLinearTime()
    {
        var readOnly = string.Join(",", Enumerable.Range(0, 100_000).Select(number => $"\"{Casing("lastUpdatedByPerson", number)}\":\"x\""));
        var unknown = string.Join(",", Enumerable.Range(0, 100_000).Select(number => $"\"u{number}\":1"));
        var body = """{"data":[{"type":"gadget","attributes":{"maker":{"name":"a",""" + readOnly + "," + unknown + "}}}]}";
        var watch = Stopwatch.StartNew();

        var actual = JsonSerializer.Deserialize<BulkCreate<Gadget>>(body, Options)!;

        Assert.Equal([new Gadget { Maker = new Maker { Name = "a" } }], actual.Data);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(30), $"Took {watch.Elapsed.TotalSeconds:F1}s.");
    }

    private static string Casing(string name, int number) =>
        string.Concat(name.Select((letter, position) =>
            (number >> position & 1) == 1 ? char.ToUpperInvariant(letter) : char.ToLowerInvariant(letter)));

    private static BulkCreate<Widget> Read(string json) =>
        JsonSerializer.Deserialize<BulkCreate<Widget>>(json, Options)!;

    public sealed record Widget : Resource
    {
        public string? Name { get; init; }

        public string? Note { get; init; }
    }

    public sealed record Sprocket : Resource
    {
        public required string Name { get; init; }

        public string? Note { get; init; }

        public IReadOnlyList<Finish>? Finishes { get; init; }

        public Fitting? Fitting { get; init; }
    }

    public sealed record Fitting
    {
        public required string Size { get; init; }
    }

    [JsonConverter(typeof(JsonStringEnumConverter<Finish>))]
    public enum Finish
    {
        Matte,
        Gloss,
    }

    public sealed record Gadget : Resource
    {
        public Maker? Maker { get; init; }
    }

    public sealed record Maker
    {
        public string? Name { get; init; }

        [ReadOnly]
        public string? LastUpdatedByPerson { get; init; }
    }
}

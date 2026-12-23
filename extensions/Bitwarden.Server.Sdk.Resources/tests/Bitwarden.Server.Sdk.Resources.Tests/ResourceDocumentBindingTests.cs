using System.Text.Json;
using System.Text.Json.Nodes;
using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class ResourceDocumentBindingTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver(),
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(EnumValues.Naming) },
    };

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void TryBind_EmptyBody_BadRequest(string body)
    {
        var failure = BindTyped(body);

        Assert.Equal(400, failure!.StatusCode);
        AssertError(Assert.Single(failure.Errors), "400", ErrorCodes.MalformedJson, ErrorTitles.MalformedJson, ErrorDetails.EmptyBody, "/");
    }

    [Fact]
    public void TryBind_MalformedJson_BadRequest()
    {
        var failure = BindTyped("""{ "data": """);

        Assert.Equal(400, failure!.StatusCode);
        AssertError(Assert.Single(failure.Errors), "400", ErrorCodes.MalformedJson, ErrorTitles.MalformedJson, ErrorDetails.MalformedJson, "/");
    }

    [Theory]
    [ClassData(typeof(UnreadableJson))]
    public void TryBind_JsonThatParsesButCannotBeRead_BadRequest(string body)
    {
        var failure = BindTyped(body);

        Assert.Equal(400, failure!.StatusCode);
        AssertError(Assert.Single(failure.Errors), "400", ErrorCodes.MalformedJson, ErrorTitles.MalformedJson, ErrorDetails.MalformedJson, "/");
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("7")]
    [InlineData("null")]
    public void TryBind_NotAnObject_Unprocessable(string body)
    {
        var failure = BindTyped(body);

        Assert.Equal(422, failure!.StatusCode);
        AssertError(Assert.Single(failure.Errors), "422", ErrorCodes.InvalidShape, ErrorTitles.InvalidShape, ErrorDetails.NotAnObject, "/");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "data": null }""")]
    [InlineData("""{ "data": " " }""")]
    public void TryBind_NoData_Required(string body)
    {
        var failure = BindTyped(body);

        Assert.Equal(422, failure!.StatusCode);
        AssertError(Assert.Single(failure.Errors), "422", ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, "The 'data' field is required.", "/data");
    }

    [Theory]
    [InlineData("""{ "data": [] }""")]
    [InlineData("""{ "data": "x" }""")]
    public void TryBind_DataNotAnObject_WrongType(string body)
    {
        var failure = BindTyped(body);

        AssertError(Assert.Single(failure!.Errors), "422", ErrorCodes.InvalidType, ErrorTitles.InvalidType, "The 'data' field must be an object.", "/data");
    }

    [Fact]
    public void TryBind_TypeAndAttributesMissing_BothRequired()
    {
        var failure = BindTyped("""{ "data": { "id": "1" } }""");

        Assert.Equal(422, failure!.StatusCode);
        Assert.Collection(
            failure.Errors,
            error => AssertError(error, "422", ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, "The 'type' field is required.", "/data/type"),
            error => AssertError(error, "422", ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, "The 'attributes' field is required.", "/data/attributes"));
    }

    [Fact]
    public void TryBind_TypeAndAttributesOfTheWrongKind_BothWrongType()
    {
        var failure = BindTyped("""{ "data": { "type": 7, "attributes": [] } }""");

        Assert.Collection(
            failure!.Errors,
            error => AssertError(error, "422", ErrorCodes.InvalidType, ErrorTitles.InvalidType, "The 'type' field must be a string.", "/data/type"),
            error => AssertError(error, "422", ErrorCodes.InvalidType, ErrorTitles.InvalidType, "The 'attributes' field must be an object.", "/data/attributes"));
    }

    // A type names one kind of resource exactly; another casing is another type.
    [Theory]
    [InlineData("widget")]
    [InlineData("Typed-Gadget")]
    public void TryBind_AnotherResourceType_Refused(string declared)
    {
        var failure = BindTyped($$"""{ "data": { "type": "{{declared}}", "attributes": { "count": 1 } } }""");

        AssertError(
            Assert.Single(failure!.Errors),
            "422",
            ErrorCodes.InvalidResourceType,
            ErrorTitles.InvalidResourceType,
            $"A resource of type 'typed-gadget' was expected, but '{declared}' was declared.",
            "/data/type");
    }

    [Fact]
    public void Unconvertible_NoPath_InvalidValueAtTheResource()
    {
        var failure = ResourceDocumentBinding.Unconvertible(null);

        AssertError(Assert.Single(failure.Errors), "422", ErrorCodes.InvalidValue, ErrorTitles.InvalidValue, "The 'data' field has an invalid value.", "/data");
    }

    [Fact]
    public void TryBind_UnknownAttribute_Dropped()
    {
        var failure = ResourceDocumentBinding.TryBind(
            """{ "data": { "type": "typed-gadget", "attributes": { "count": 1, "retired": "x" } } }""",
            Options.GetTypeInfo(typeof(TypedGadget)),
            "typed-gadget",
            new HashSet<string>(),
            out var document);

        Assert.Null(failure);
        Assert.False(document!["data"]!["attributes"]!.AsObject().ContainsKey("retired"));
    }

    [Fact]
    public void TryBind_ReadOnlyDocumentMember_DroppedAndTheRestKept()
    {
        var failure = ResourceDocumentBinding.TryBind(
            """{ "data": { "type": "typed-gadget", "attributes": { "count": 1 } }, "meta": { "affectedCount": 9 }, "note": "kept" }""",
            Options.GetTypeInfo(typeof(TypedGadget)),
            "typed-gadget",
            new HashSet<string> { "meta" },
            out var document);

        Assert.Null(failure);
        Assert.Equal(["data", "note"], document!.Select(member => member.Key));
    }

    [Fact]
    public void TryBind_DataAndReadOnlyMembersInAnotherCasing_Dropped()
    {
        var failure = ResourceDocumentBinding.TryBind(
            """
            {
              "data": { "type": "typed-gadget", "attributes": { "count": 1 } },
              "Data": { "type": "another", "createdBy": "someone" },
              "META": { "affectedCount": 9 }
            }
            """,
            Options.GetTypeInfo(typeof(TypedGadget)),
            "typed-gadget",
            new HashSet<string> { "meta" },
            out var document);

        Assert.Null(failure);
        Assert.Equal(["data"], document!.Select(member => member.Key));
    }

    [Fact]
    public void TryBind_DataOnlyInAnotherCasing_Required()
    {
        var failure = BindTyped("""{ "Data": { "type": "typed-gadget", "attributes": { "count": 1 } } }""");

        Assert.Equal(422, failure!.StatusCode);
        AssertError(Assert.Single(failure.Errors), "422", ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, "The 'data' field is required.", "/data");
    }

    // A non-nullable member must be sent; null counts as not sent.
    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "count": null }""")]
    public void TryBind_NonNullableAttributeAbsent_Required(string attributes)
    {
        var failure = BindTyped($$"""{ "data": { "type": "typed-gadget", "attributes": {{attributes}} } }""");

        AssertError(Assert.Single(failure!.Errors), "422", ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, "The 'count' field is required.", "/data/attributes/count");
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{ "note": null }""")]
    public void TryBind_RequiredNullableAttributeAbsent_Required(string attributes)
    {
        var failure = ResourceDocumentBinding.TryBind(
            $$"""{ "data": { "type": "required-gadget", "attributes": {{attributes}} } }""",
            Options.GetTypeInfo(typeof(RequiredGadget)),
            "required-gadget",
            new HashSet<string>(),
            out _);

        AssertError(Assert.Single(failure!.Errors), "422", ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, "The 'note' field is required.", "/data/attributes/note");
    }

    [Fact]
    public void TryBind_MembersTheDeserializerCannotSetAbsent_OnlyTheSettableOneRequired()
    {
        var failure = ResourceDocumentBinding.TryBind(
            """{ "data": { "type": "computed-gadget", "attributes": {} } }""",
            Options.GetTypeInfo(typeof(ComputedGadget)),
            "computed-gadget",
            new HashSet<string>(),
            out _);

        AssertError(Assert.Single(failure!.Errors), "422", ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, "The 'count' field is required.", "/data/attributes/count");
    }

    [Fact]
    public void TryBind_EveryKindOfValueRight_Accepted()
    {
        var failure = BindTyped(
            """
            { "data": { "type": "typed-gadget", "attributes": {
              "count": 1, "flag": true, "ratio": 0.5, "name": "fake", "when": "2026-01-02T03:04:05Z",
              "colour": "DARK_BLUE", "colours": ["RED"], "palette": ["DARK_BLUE"], "tags": ["a"],
              "labels": { "k": "v" }, "part": { "name": "p" }
            } } }
            """);

        Assert.Null(failure);
    }

    [Theory]
    [InlineData("flag", "\"yes\"", "a boolean")]
    [InlineData("ratio", "\"0.5\"", "a number")]
    [InlineData("ratio", "true", "a number")]
    [InlineData("name", "7", "a string")]
    [InlineData("when", "7", "a string")]
    [InlineData("colour", "7", "a string")]
    [InlineData("tags", "\"a\"", "an array")]
    [InlineData("labels", "[]", "an object")]
    [InlineData("part", "7", "an object")]
    public void TryBind_AValueOfTheWrongKind_WrongType(string member, string value, string expected)
    {
        var failure = BindTyped($$"""{ "data": { "type": "typed-gadget", "attributes": { "count": 1, "{{member}}": {{value}} } } }""");

        var error = Assert.Single(failure!.Errors, error => error.Source?.Pointer == $"/data/attributes/{member}");
        AssertError(error, "422", ErrorCodes.InvalidType, ErrorTitles.InvalidType, $"The '{member}' field must be {expected}.", $"/data/attributes/{member}");
    }

    [Theory]
    [InlineData("day", "\"2026-01-02\"")]
    [InlineData("time", "\"03:04:05\"")]
    [InlineData("link", "\"https://example.com\"")]
    [InlineData("release", "\"1.2.3\"")]
    [InlineData("letter", "\"a\"")]
    [InlineData("bytes", "\"AQID\"")]
    [InlineData("half", "0.5")]
    [InlineData("large", "7")]
    [InlineData("largeUnsigned", "7")]
    [InlineData("anything", "7")]
    [InlineData("anything", "\"text\"")]
    [InlineData("anything", "[1]")]
    [InlineData("anything", "{}")]
    public void TryBind_AValueTheDeserializerCanRead_Accepted(string member, string value)
    {
        var failure = ResourceDocumentBinding.TryBind(
            $$"""{ "data": { "type": "scalar-gadget", "attributes": { "{{member}}": {{value}} } } }""",
            Options.GetTypeInfo(typeof(ScalarGadget)),
            "scalar-gadget",
            new HashSet<string>(),
            out var document);

        Assert.Null(failure);
        var gadget = document!["data"]!["attributes"].Deserialize<ScalarGadget>(Options);
        Assert.NotNull(Options.GetTypeInfo(typeof(ScalarGadget)).Properties.Single(property => property.Name == member).Get!(gadget!));
    }

    [Theory]
    [InlineData("day", "7", "a string")]
    [InlineData("bytes", "[1]", "a string")]
    [InlineData("large", "\"7\"", "a number")]
    public void TryBind_AScalarOfTheWrongKind_WrongType(string member, string value, string expected)
    {
        var failure = ResourceDocumentBinding.TryBind(
            $$"""{ "data": { "type": "scalar-gadget", "attributes": { "{{member}}": {{value}} } } }""",
            Options.GetTypeInfo(typeof(ScalarGadget)),
            "scalar-gadget",
            new HashSet<string>(),
            out _);

        AssertError(Assert.Single(failure!.Errors), "422", ErrorCodes.InvalidType, ErrorTitles.InvalidType, $"The '{member}' field must be {expected}.", $"/data/attributes/{member}");
    }

    [Fact]
    public void TryBind_AnEnumeratedValueNotPermitted_InvalidValueListingThem()
    {
        var failure = BindTyped("""{ "data": { "type": "typed-gadget", "attributes": { "count": 1, "colour": "PINK" } } }""");

        AssertError(
            Assert.Single(failure!.Errors),
            "422",
            ErrorCodes.InvalidValue,
            ErrorTitles.InvalidValue,
            "The 'colour' field must be one of: RED, DARK_BLUE.",
            "/data/attributes/colour");
    }

    [Theory]
    [InlineData("colours")]
    [InlineData("palette")]
    public void TryBind_EnumeratedValuesInAListNotPermitted_EachRefusedAtItsIndex(string member)
    {
        var failure = BindTyped($$"""{ "data": { "type": "typed-gadget", "attributes": { "count": 1, "{{member}}": ["RED", "PINK", "DARK_BLUE", "TEAL"] } } }""");

        Assert.Equal(
            [$"/data/attributes/{member}/1", $"/data/attributes/{member}/3"],
            failure!.Errors.Select(error => error.Source?.Pointer));
        Assert.All(failure.Errors, error => Assert.Equal(ErrorCodes.InvalidValue, error.Code));
    }

    [Fact]
    public void TryBind_SeveralAttributesWrong_EveryOneReported()
    {
        var failure = BindTyped("""{ "data": { "type": "typed-gadget", "attributes": { "flag": 1, "colour": "PINK" } } }""");

        Assert.Equal(
            ["/data/attributes/flag", "/data/attributes/colour", "/data/attributes/count"],
            failure!.Errors.Select(error => error.Source?.Pointer));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("  padded  ")]
    public void TryBind_VerbatimMember_KeptAsSent(string value)
    {
        var attributes = BindVerbatim($$"""{ "data": { "type": "gadget", "attributes": { "exact": "{{value}}" } } }""");

        Assert.Equal(value, attributes["exact"]?.GetValue<string>());
    }

    [Fact]
    public void TryBind_VerbatimMemberNull_StillAbsent()
    {
        var attributes = BindVerbatim("""{ "data": { "type": "gadget", "attributes": { "exact": null } } }""");

        Assert.False(attributes.ContainsKey("exact"));
    }

    [Fact]
    public void TryBind_OrdinaryMember_TrimmedAndBlankDropped()
    {
        var attributes = BindVerbatim("""{ "data": { "type": "gadget", "attributes": { "cleaned": "  padded  ", "blank": "   " } } }""");

        Assert.Equal("padded", attributes["cleaned"]?.GetValue<string>());
        Assert.False(attributes.ContainsKey("blank"));
    }

    [Theory]
    [InlineData("""[{"kind":"human_approval"}]""")]
    [InlineData("""{"kind":"human_approval"}""")]
    [InlineData("\"text\"")]
    [InlineData("7")]
    [InlineData("true")]
    public void TryBind_AnyJsonInAFreeFormMember_Accepted(string value)
    {
        var failure = BindFreeForm($$"""{ "data": { "type": "gadget", "attributes": { "element": {{value}}, "node": {{value}} } } }""");

        Assert.Null(failure);
    }

    [Theory]
    [InlineData("\"a\\u0000\"", "/data/attributes/node")]
    [InlineData("\"\\u0000\"", "/data/attributes/node")]
    [InlineData("[\"a\",\"b\\u0000\"]", "/data/attributes/node/1")]
    [InlineData("[\"\\u0000\",\"\\u0000\"]", "/data/attributes/node/0")]
    [InlineData("{\"inner\":[{\"note\":\"\\u0000a\"}]}", "/data/attributes/node/inner/0/note")]
    [InlineData("{\"a/b~c\":\"\\u0000\"}", "/data/attributes/node/a~1b~0c")]
    public void TryBind_ANullCharacterInAString_RefusedAtTheFirst(string value, string pointer)
    {
        var actual = BindFreeForm($$"""{ "data": { "type": "gadget", "attributes": { "node": {{value}} } } }""");

        AssertError(
            Assert.Single(actual!.Errors), "422", "invalid-value", "A field has an invalid value.",
            "The 'node' field must not contain a null character.", pointer);
    }

    // A member an object's type requires, left out, is refused at its own pointer, at any depth and inside a list, rather
    // than left to the deserializer, which throws; sent as null, it is the model's validation to judge.
    [Theory]
    [ClassData(typeof(RequiredMembersLeftOut))]
    public void TryBind_ARequiredMemberOfAnObjectLeftOut_Required(string attributes, string pointer)
    {
        var body = JsonNode.Parse(attributes)!.AsObject();
        body["count"] = 1;

        var failure = BindTyped($$"""{ "data": { "type": "typed-gadget", "attributes": {{body.ToJsonString()}} } }""");

        var field = pointer[(pointer.LastIndexOf('/') + 1)..];
        AssertError(Assert.Single(failure!.Errors), "422", ErrorCodes.FieldRequired, ErrorTitles.FieldRequired, $"The '{field}' field is required.", pointer);
    }

    [Theory]
    [ClassData(typeof(RequiredMembersSent))]
    public void TryBind_EveryRequiredMemberOfAnObjectSent_Accepted(string attributes)
    {
        var failure = BindTyped($$"""{ "data": { "type": "typed-gadget", "attributes": {{attributes}} } }""");

        Assert.Null(failure);
    }

    [Fact]
    public void TryBind_ReadOnlyMembersOfNestedObjects_DroppedAtAnyDepth()
    {
        var failure = ResourceDocumentBinding.TryBind(
            """
            {
              "data": {
                "type": "nested-gadget",
                "attributes": {
                  "step": { "title": "a", "approvedBy": "x", "ApprovedBy": "x", "next": { "title": "b", "approvedBy": "x" } },
                  "steps": [ { "title": "c", "approvedBy": "x" } ],
                  "stepsByName": { "first": { "title": "d", "approvedBy": "x" } }
                }
              }
            }
            """,
            Options.GetTypeInfo(typeof(NestedGadget)),
            "nested-gadget",
            new HashSet<string>(),
            out var document);

        Assert.Null(failure);
        Assert.Equal(
            """{"step":{"title":"a","next":{"title":"b"}},"steps":[{"title":"c"}],"stepsByName":{"first":{"title":"d"}}}""",
            document!["data"]!["attributes"]!.ToJsonString());
    }

    [Fact]
    public void TryBind_MembersThatOverrideAReadOnlyAndAVerbatimOne_TreatedAsTheyAre()
    {
        var failure = ResourceDocumentBinding.TryBind(
            """{ "data": { "type": "overriding-gadget", "attributes": { "owner": "x", "exact": " padded " } } }""",
            Options.GetTypeInfo(typeof(OverridingGadget)),
            "overriding-gadget",
            new HashSet<string>(),
            out var document);

        Assert.Null(failure);
        Assert.Equal("""{"exact":" padded "}""", document!["data"]!["attributes"]!.ToJsonString());
    }

    [Fact]
    public void TryBind_AnArrayInAnObjectMember_StillRefused()
    {
        var failure = BindFreeForm("""{ "data": { "type": "gadget", "attributes": { "part": [] } } }""");

        Assert.NotNull(failure);
        Assert.Equal("/data/attributes/part", failure.Errors[0].Source?.Pointer);
    }

    private static JsonObject BindVerbatim(string body)
    {
        var failure = ResourceDocumentBinding.TryBind(body, Options.GetTypeInfo(typeof(VerbatimGadget)), "gadget", new HashSet<string>(), out var document);

        Assert.Null(failure);
        return document!["data"]!["attributes"]!.AsObject();
    }

    private static DocumentFailure? BindTyped(string body) =>
        ResourceDocumentBinding.TryBind(body, Options.GetTypeInfo(typeof(TypedGadget)), "typed-gadget", new HashSet<string>(), out _);

    private static void AssertError(Error error, string status, string code, string title, string detail, string pointer)
    {
        Assert.Equal(status, error.Status);
        Assert.Equal(code, error.Code);
        Assert.Equal(title, error.Title);
        Assert.Equal(detail, error.Detail);
        Assert.Equal(pointer, error.Source?.Pointer);
    }

    private static DocumentFailure? BindFreeForm(string body) =>
        ResourceDocumentBinding.TryBind(body, Options.GetTypeInfo(typeof(FreeFormGadget)), "gadget", new HashSet<string>(), out _);

    public sealed record VerbatimGadget : Resource
    {
        [Verbatim]
        public string? Exact { get; init; }

        public string? Cleaned { get; init; }

        public string? Blank { get; init; }
    }

    public sealed record FreeFormGadget : Resource
    {
        public JsonElement? Element { get; init; }

        public JsonNode? Node { get; init; }

        public Part? Part { get; init; }
    }

    public enum Colour
    {
        Red,
        DarkBlue,
    }

    public sealed record TypedGadget : Resource
    {
        public int Count { get; init; }

        public bool? Flag { get; init; }

        public decimal? Ratio { get; init; }

        public string? Name { get; init; }

        public DateTimeOffset? When { get; init; }

        public Colour? Colour { get; init; }

        public List<Colour>? Colours { get; init; }

        public Colour[]? Palette { get; init; }

        public IReadOnlyList<string>? Tags { get; init; }

        public Dictionary<string, string>? Labels { get; init; }

        public Part? Part { get; init; }

        public Place? Place { get; init; }

        public List<Place>? Places { get; init; }
    }

    public sealed record ScalarGadget : Resource
    {
        public DateOnly? Day { get; init; }

        public TimeOnly? Time { get; init; }

        public Uri? Link { get; init; }

        public Version? Release { get; init; }

        public char? Letter { get; init; }

        public byte[]? Bytes { get; init; }

        public Half? Half { get; init; }

        public Int128? Large { get; init; }

        public UInt128? LargeUnsigned { get; init; }

        public object? Anything { get; init; }
    }

    public sealed record ComputedGadget(int Count) : Resource
    {
        public int Count { get; } = Count;

        public bool Big => Count > 3;

        [System.Text.Json.Serialization.JsonIgnore]
        public int Ignored { get; init; }
    }

    public sealed record RequiredGadget : Resource
    {
        public required string? Note { get; init; }
    }

    public abstract record OwnedGadget : Resource
    {
        [ReadOnly]
        public virtual string? Owner { get; init; }

        [Verbatim]
        public virtual string? Exact { get; init; }
    }

    public sealed record OverridingGadget : OwnedGadget
    {
        public override string? Owner { get; init; }

        public override string? Exact { get; init; }
    }

    public sealed record NestedGadget : Resource
    {
        public Step? Step { get; init; }

        public List<Step>? Steps { get; init; }

        public Dictionary<string, Step>? StepsByName { get; init; }
    }

    public sealed record Step
    {
        public string? Title { get; init; }

        [ReadOnly]
        public string? ApprovedBy { get; init; }

        public Step? Next { get; init; }
    }

    public sealed record Part
    {
        public string? Name { get; init; }
    }

    public sealed record Place
    {
        public required string Country { get; init; }

        public required string PostalCode { get; init; }

        public Place? Beside { get; init; }
    }

    public sealed class RequiredMembersLeftOut : TheoryData<string, string>
    {
        public RequiredMembersLeftOut()
        {
            Add(new TheoryDataRow<string, string>(
                """
                { "place": { "postalCode": "10001" } }
                """,
                "/data/attributes/place/country")
            { TestDisplayName = "The first required member of an object" });
            Add(new TheoryDataRow<string, string>(
                """
                { "place": { "country": "US" } }
                """,
                "/data/attributes/place/postalCode")
            { TestDisplayName = "The second required member of an object" });
            Add(new TheoryDataRow<string, string>(
                """
                {
                  "place": {
                    "country": "US",
                    "postalCode": "10001",
                    "beside": { "country": "CA" }
                  }
                }
                """,
                "/data/attributes/place/beside/postalCode")
            { TestDisplayName = "A required member two objects deep" });
            Add(new TheoryDataRow<string, string>(
                """
                {
                  "places": [
                    { "country": "US", "postalCode": "10001" },
                    { "postalCode": "10001" }
                  ]
                }
                """,
                "/data/attributes/places/1/country")
            { TestDisplayName = "A required member of the second object in a list" });
        }
    }

    public sealed class RequiredMembersSent : TheoryData<string>
    {
        public RequiredMembersSent()
        {
            Add(new TheoryDataRow<string>(
                """
                { "count": 1, "place": { "country": "US", "postalCode": "10001" } }
                """)
            { TestDisplayName = "Every required member sent" });
            Add(new TheoryDataRow<string>(
                """
                { "count": 1, "place": { "country": null, "postalCode": "10001" } }
                """)
            { TestDisplayName = "A required member sent as null" });
            Add(new TheoryDataRow<string>(
                """
                { "count": 1, "places": [ { "Country": "US", "PostalCode": "10001" } ] }
                """)
            { TestDisplayName = "Required members named in another casing" });
        }
    }

    public sealed class UnreadableJson : TheoryData<string>
    {
        public UnreadableJson()
        {
            Add(new TheoryDataRow<string>(
                """
                { "data": { "type": "typed-gadget", "attributes": { "count": 1 } }, "data": {} }
                """)
            { TestDisplayName = "A repeated name in the document" });
            Add(new TheoryDataRow<string>(
                """
                { "data": { "type": "typed-gadget", "attributes": { "count": 1, "place": { "country": "US", "country": "CA" } } } }
                """)
            { TestDisplayName = "A repeated name in a nested object" });
            Add(new TheoryDataRow<string>(
                """
                { "data": { "type": "typed-gadget", "attributes": { "count": 1, "name": "\ud800" } } }
                """)
            { TestDisplayName = "Half a surrogate pair in a string" });
            Add(new TheoryDataRow<string>(
                """
                { "data": { "type": "typed-gadget", "attributes": { "count": 1, "tags": ["a", "\ud800"] } } }
                """)
            { TestDisplayName = "Half a surrogate pair in a list" });
            Add(new TheoryDataRow<string>(
                """
                { "data": { "type": "typed-gadget", "attributes": { "count": 1, "\ud800": 1 } } }
                """)
            { TestDisplayName = "Half a surrogate pair in a name" });
            Add(new TheoryDataRow<string>(
                """
                { "\ud800": 1 }
                """)
            { TestDisplayName = "Half a surrogate pair in the only name" });
        }
    }
}

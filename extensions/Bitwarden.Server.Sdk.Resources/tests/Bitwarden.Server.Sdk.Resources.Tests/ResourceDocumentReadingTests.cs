using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class ResourceDocumentReadingTests
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        Converters = { new ResourceDocumentJsonConverterFactory(), new JsonStringEnumConverter(EnumValues.Naming) },
    };

    // meta is the server's to write; a caller sending it is not refused, and it is not read.
    [Fact]
    public async Task ReadAsync_ReadOnlyDocumentMemberSent_Dropped()
    {
        var http = Request("""{"data":{"type":"widget","attributes":{"name":"fake"}},"meta":{"note":"n"}}""");

        var (document, _) = await ResourceDocumentReading.ReadAsync(http, typeof(ResourceDocument<Widget>), typeof(Widget), Options);

        Assert.Null(Assert.IsType<ResourceDocument<Widget>>(document).Meta);
    }

    [Fact]
    public async Task ReadAsync_UnusableBody_FailureReturnedAndLeftInTheItems()
    {
        var http = Request("");

        var (document, failure) = await ResourceDocumentReading.ReadAsync(http, typeof(ResourceDocument<Widget>), typeof(Widget), Options);

        Assert.Null(document);
        Assert.NotNull(failure);
        Assert.Equal(StatusCodes.Status400BadRequest, failure.StatusCode);
        Assert.Equal("The request body is empty.", Assert.Single(failure.Errors).Detail);
        Assert.Same(failure, http.Items[ResourceDocumentReading.FailureKey]);
    }

    // Only id and type come from beside attributes. The options read members ignoring case, as a
    // host's do, so the member's casing must not matter; nor its value, which is never read.
    [Theory]
    [ClassData(typeof(MembersBesideAttributes))]
    public async Task ReadAsync_AMemberBesideAttributes_NotBound(string member)
    {
        var http = Request($$"""{"data":{"type":"widget",{{member}},"attributes":{"name":"fake"} } }""");

        var (document, failure) = await ResourceDocumentReading.ReadAsync(http, typeof(ResourceDocument<Widget>), typeof(Widget), Options);

        Assert.Null(failure);
        Assert.Equal(new Widget { Name = "fake" }, Assert.IsType<ResourceDocument<Widget>>(document).Data);
    }

    // Each value is the JSON kind its member takes, so binding passes it, but not one its type can
    // hold. The caller's mistake, refused at the value; the detail does not repeat what was sent.
    [Theory]
    [ClassData(typeof(ValuesTheirTypesCannotHold))]
    public async Task ReadAsync_AValueItsTypeCannotHold_InvalidValueAtIt(string member, string pointer, string field)
    {
        var http = Request($$"""{"data":{"type":"widget","attributes":{"name":"fake",{{member}} } } }""");

        var (document, failure) = await ResourceDocumentReading.ReadAsync(http, typeof(ResourceDocument<Widget>), typeof(Widget), Options);

        Assert.Null(document);
        Assert.NotNull(failure);
        Assert.Equal(StatusCodes.Status422UnprocessableEntity, failure.StatusCode);
        var error = Assert.Single(failure.Errors);
        Assert.Equal(Bitwarden.Server.Sdk.Errors.ErrorCodes.InvalidValue, error.Code);
        Assert.Equal(Bitwarden.Server.Sdk.Errors.ErrorTitles.InvalidValue, error.Title);
        Assert.Equal($"The '{field}' field has an invalid value.", error.Detail);
        Assert.Equal(pointer, error.Source?.Pointer);
        Assert.Same(failure, http.Items[ResourceDocumentReading.FailureKey]);
    }

    public sealed class MembersBesideAttributes : TheoryData<string>
    {
        public MembersBesideAttributes()
        {
            Add(new TheoryDataRow<string>(
                """
                "createdBy":"x"
                """)
            { TestDisplayName = "Read-only text" });

            Add(new TheoryDataRow<string>(
                """
                "CreatedBy":"x"
                """)
            { TestDisplayName = "Read-only text in another casing" });

            Add(new TheoryDataRow<string>(
                """
                "createdAt":"not a date"
                """)
            { TestDisplayName = "Read-only date that is not one" });

            Add(new TheoryDataRow<string>(
                """
                "name":"outside"
                """)
            { TestDisplayName = "An attribute" });
        }
    }

    public sealed class ValuesTheirTypesCannotHold : TheoryData<string, string, string>
    {
        public ValuesTheirTypesCannotHold()
        {
            Add(new TheoryDataRow<string, string, string>(
                """
                "key":"abc"
                """,
                "/data/attributes/key",
                "key")
            { TestDisplayName = "Text for a Guid" });

            Add(new TheoryDataRow<string, string, string>(
                """
                "when":"2024-13-45"
                """,
                "/data/attributes/when",
                "when")
            { TestDisplayName = "A month past December" });

            Add(new TheoryDataRow<string, string, string>(
                """
                "count":1e20
                """,
                "/data/attributes/count",
                "count")
            { TestDisplayName = "A number too large for an int" });

            Add(new TheoryDataRow<string, string, string>(
                """
                "color":"dark_blue"
                """,
                "/data/attributes/color",
                "color")
            { TestDisplayName = "An unpublished enumeration name" });

            Add(new TheoryDataRow<string, string, string>(
                """
                "part":{"size":"abc"}
                """,
                "/data/attributes/part/size",
                "size")
            { TestDisplayName = "Inside a nested object" });

            Add(new TheoryDataRow<string, string, string>(
                """
                "parts":[{"size":1},{"size":"abc"}]
                """,
                "/data/attributes/parts/1/size",
                "size")
            { TestDisplayName = "Inside a list" });
        }
    }

    private static DefaultHttpContext Request(string body)
    {
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(body));

        return http;
    }

    public sealed record Widget : Resource
    {
        public string? Name { get; init; }

        public Guid? Key { get; init; }

        public DateTimeOffset? When { get; init; }

        public int? Count { get; init; }

        public Shade? Color { get; init; }

        public Part? Part { get; init; }

        public List<Part>? Parts { get; init; }
    }

    public enum Shade
    {
        Red,
        DarkBlue,
    }

    public sealed record Part
    {
        public int? Size { get; init; }
    }
}

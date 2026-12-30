using System.Text;
using System.Text.Json;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class DocumentJsonTests
{
    [Fact]
    public void Read_AnObject_IsReturnedWhole()
    {
        var actual = Read("""{"data":{"name":"a"},"meta":{"note":"n"}}""");

        Assert.Equal("""{"data":{"name":"a"},"meta":{"note":"n"}}""", actual);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("5")]
    public void Read_NotAnObject_IsRefused(string json)
    {
        var actual = Assert.Throws<JsonException>(() => Read(json));

        Assert.Equal("A document must be a JSON object.", actual.Message);
    }

    [Theory]
    [ClassData(typeof(UnreadableDocuments))]
    public void Read_ADocumentThatParsesButCannotBeRead_IsRefused(string json)
    {
        var actual = Assert.Throws<JsonException>(() => Read(json));

        Assert.Equal("A document must not repeat a member's name or hold text that is not valid Unicode.", actual.Message);
    }

    [Fact]
    public void Read_DataInAnotherCasing_IsDropped()
    {
        Assert.Equal("""{"data":1}""", Read("""{"Data":0,"data":1,"DATA":2}"""));
    }

    private static string Read(string json)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        reader.Read();

        return DocumentJson.Read(ref reader, "A document").ToJsonString();
    }

    public sealed class UnreadableDocuments : TheoryData<string>
    {
        public UnreadableDocuments()
        {
            Add(new TheoryDataRow<string>(
                """
                {"data":1,"data":2}
                """)
            { TestDisplayName = "Repeated name" });

            Add(new TheoryDataRow<string>(
                """
                {"data":[{"attributes":{"name":"a","name":"b"}}]}
                """)
            { TestDisplayName = "Repeated name at depth" });

            Add(new TheoryDataRow<string>(
                """
                {"data":[{"lid":"\uD800"}]}
                """)
            { TestDisplayName = "Half a surrogate pair in text" });

            Add(new TheoryDataRow<string>(
                """
                {"data":{"\uD800":1}}
                """)
            { TestDisplayName = "Half a surrogate pair in a name" });
        }
    }
}

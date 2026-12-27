using Bitwarden.Server.Sdk.Resources.Endpoints;

namespace Bitwarden.Server.Sdk.Resources.Tests.Endpoints;

/// <summary>
/// A failure's key, as binding or validation names it, becomes a pointer into the wire document,
/// where a resource's members sit under <c>attributes</c>.
/// </summary>
public sealed class RequestPointerTests
{
    [Theory]
    [InlineData("", "/data")]
    [InlineData("$", "/data")]
    [InlineData("Data.Email", "/data/attributes/email")]
    [InlineData("$.data.email", "/data/attributes/email")]
    [InlineData("Data.Address.Zip", "/data/attributes/address/zip")]
    [InlineData("Data.Id", "/data/id")]
    [InlineData("$.data.type", "/data/type")]
    [InlineData("Data", "/data")]
    [InlineData("Data[1].Name", "/data/1/attributes/name")]
    [InlineData("$.data[1].lid", "/data/1/lid")]
    [InlineData("$.data[0].id", "/data/0/id")]
    [InlineData("Data[2]", "/data/2")]
    [InlineData("Items[Home].Number", "/items/Home/number")]
    [InlineData("Data.Lines[Home].Number", "/data/attributes/lines/Home/number")]
    [InlineData("Items[a/b~c]", "/items/a~1b~0c")]
    [InlineData("Items[open", "/items/open")]
    [InlineData("Name", "/name")]
    public void For_Key_IntoTheWireDocument(string key, string expected)
    {
        Assert.Equal(expected, RequestPointer.For(key));
    }

    [Theory]
    [InlineData("Data.Every.Folder", "/data/folder")]
    [InlineData("Data.Each[1].Folder", "/data/1/folder")]
    [InlineData("Data.Each[1]", "/data/1")]
    [InlineData("Data", "/data")]
    [InlineData("$.data.folder", "/data/folder")]
    [InlineData("$.data.every", "/data/every")]
    [InlineData("Ids[1]", "/ids/1")]
    public void For_BulkActionKey_IntoThePlainData(string key, string expected)
    {
        Assert.Equal(expected, RequestPointer.For(key, plainData: true));
    }
}

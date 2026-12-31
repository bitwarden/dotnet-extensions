namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class UnsignedSharedKeyFormatTests
{
    // Expected values were recorded from the server's UnsignedSharedKeyAttribute. On a mismatch, fix IsWellFormed, not the table.
    [Theory]
    [InlineData("3.QmFzZTY0UGFydA==", true)]
    [InlineData("4.QmFzZTY0UGFydA==", true)]
    [InlineData("5.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==", true)]
    [InlineData("6.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==", true)]
    [InlineData("2GCEAAECAw==", true)]
    [InlineData("Test", false)]
    [InlineData("", false)]
    [InlineData(".", false)]
    [InlineData("254.QmFzZTY0UGFydA==", false)]
    [InlineData("3.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==", false)]
    [InlineData("4.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==", false)]
    [InlineData("5.QmFzZTY0UGFydA==", false)]
    [InlineData("5.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==|QmFzZTY0UGFydA==", false)]
    [InlineData("6.QmFzZTY0UGFydA==", false)]
    [InlineData("6.QmFzZTY0UGFydA==|QmFzZTY0UGFydA==|QmFzZTY0UGFydA==", false)]
    [InlineData("0.AAECAwQFBgcICQoLDA0ODw==|Y3Q=", false)]
    [InlineData("2.AAECAwQFBgcICQoLDA0ODw==|QmFzZTY0UGFydA==|AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=", false)]
    [InlineData("7.QmFzZTY0UGFydA==", false)]
    [InlineData("AAECAwQFBgcICQoLDA0ODw==|Y3Q=", false)]
    [InlineData("4.AA!!", false)]
    [InlineData("2GCE", false)]
    [InlineData("2GCEAAEC!!==", false)]
    [InlineData("2GBEAAECAw==", false)]
    [InlineData("2GCEAAEC|Y3Q=", false)]
    [InlineData("4.2GCEAAECAw==", true)]
    [InlineData("Rsa2048_OaepSha1_B64.AAAA", true)]
    [InlineData("rsa2048_oaepsha1_b64.AAAA", false)]
    // The server combines the numbers of names joined by a comma: 2 | 4 is 6, and 3 | 4 is 7.
    [InlineData("AesCbc256_HmacSha256_B64,Rsa2048_OaepSha1_B64.AAAA|AAAA", true)]
    [InlineData("Rsa2048_OaepSha256_B64,Rsa2048_OaepSha1_B64.AAAA", false)]
    public void IsWellFormed_AnyString_IsTheServersVerdict(string value, bool server)
    {
        Assert.Equal(server, new UnsignedSharedKeyFormat().IsWellFormed(value));
    }

    [Theory]
    [InlineData("2GCE", 9_996, true)]
    [InlineData("2GCE", 10_000, false)]
    [InlineData("4.", 9_996, true)]
    [InlineData("4.", 10_000, false)]
    public void IsWellFormed_ByLength_IsHeldTo10000Characters(string start, int more, bool server)
    {
        var value = start + new string('A', more);

        Assert.Equal(server, new UnsignedSharedKeyFormat().IsWellFormed(value));
    }

    [Fact]
    public void IsWellFormed_Null_IsNotWellFormed()
    {
        Assert.False(new UnsignedSharedKeyFormat().IsWellFormed(null!));
    }
}

using System.Text;

namespace Bitwarden.Server.Sdk.CryptoPrimitives.Tests;

public sealed class CacheKeyTests
{
    // 00 01 02 ... 1f
    private static readonly byte[] SequentialBytes = [.. Enumerable.Range(0, CacheKey.Length).Select(i => (byte)i)];
    private const string SequentialBase64 = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

    private static readonly CacheSecret Secret = new(SequentialBytes);

    // Vectors computed independently with Python's hmac and hashlib:
    // hmac.new(secret, b"".join(b"\x01" + struct.pack(">Q", len(b)) + b for b in utf8_params), sha256)
    public static TheoryData<CacheSecret, string[], string> Vectors => new()
    {
        { CacheSecret.Development, [], "b613679a0814d9ec772f95d778c35fc5ff1697c493715653c6c712144292c5ad" },
        { CacheSecret.Development, [""], "0b39f1b455f78dfe6134c2b76d62138641d616eacf386be3610901b164b88422" },
        { CacheSecret.Development, ["a"], "da13a9c13b397f26400b1224f845db3c76ae0b07be8212a4aab544fe4439b5e9" },
        { CacheSecret.Development, ["ab", "c"], "5c0936f6308b27e80171dafc5a829aa9668f5446456bf49b6541616a56522db0" },
        { CacheSecret.Development, ["a", "bc"], "9ee4501335bc773dda9338cec0e070a67efcf891da4ece815c7cb1efc45f97b9" },
        { Secret, ["account-by-email", "user@example.com"], "c9985ba7c2f4323abaedfc7132dfe08773a95cf6d69b98871eea825ed4a34745" },
        { Secret, ["grüße", "€", "\U0001F600"], "15d58ef5154e2249b19c99c229574e43bd887e9d90178214946d8cb2f3725c46" },
    };

    // Vectors computed independently with Python's hmac and hashlib, type 1 for str and 2 for bytes:
    // hmac.new(secret, b"".join(bytes([type]) + struct.pack(">Q", len(b)) + b for type, b in params), sha256)
    public static TheoryData<CacheSecret, CacheKeyParameter[], string> TypedVectors => new()
    {
        { CacheSecret.Development, [""], "0b39f1b455f78dfe6134c2b76d62138641d616eacf386be3610901b164b88422" },
        { CacheSecret.Development, [Array.Empty<byte>()], "21896aa68dba416d4c646fc6d3e7bedfc421420b67a22da784da050f95f0a521" },
        { Secret, ["ab"], "22ea0b879c3071051ee29934846d9c1e4c2f8f33e476039962cda27431ae391a" },
        { Secret, ["ab"u8.ToArray()], "11f549863fd8c36f5c7ecc37d83b66a1d1432c7c158bc27a3ad9716f4059cf52" },
        { Secret, ["ab", "c"], "b207958808a0b24ceb12313d7ec0d1553417a92cff614c7b115539142e3e2ee0" },
        { Secret, ["request-fingerprint", "POST", "/grüße", new byte[] { 0x00, 0x80, 0xff }], "2f9e00cf9d89f1c2c0c3c952098419cc6c243cd65abaa6643ced77719d7bcd8e" },
    };

    [Theory]
    [MemberData(nameof(Vectors))]
    public void DeriveCacheKey_MatchesVector(CacheSecret secret, string[] parameters, string expected)
    {
        var key = CacheKey.DeriveCacheKey(secret, parameters);

        Assert.Equal(expected, Convert.ToHexStringLower(key.AsSpan()));
    }

    [Theory]
    [MemberData(nameof(TypedVectors))]
    public void DeriveCacheKey_TextAndBytes_MatchesVector(CacheSecret secret, CacheKeyParameter[] parameters, string expected)
    {
        var key = CacheKey.DeriveCacheKey(secret, parameters);

        Assert.Equal(expected, Convert.ToHexStringLower(key.AsSpan()));
    }

    [Fact]
    public void DeriveCacheKey_TextAndItsUtf8Bytes_Differ()
    {
        CacheKeyParameter text = "ab";
        CacheKeyParameter bytes = "ab"u8.ToArray();

        Assert.NotEqual(CacheKey.DeriveCacheKey(Secret, text), CacheKey.DeriveCacheKey(Secret, bytes));
    }

    [Fact]
    public void DeriveCacheKey_TextParameter_MatchesStringOverload()
    {
        CacheKeyParameter text = "ab";

        Assert.Equal(CacheKey.DeriveCacheKey(Secret, "ab"), CacheKey.DeriveCacheKey(Secret, text));
    }

    [Fact]
    public void DeriveCacheKey_ArrayAndMemory_Match()
    {
        byte[] bytes = [1, 2, 3];
        ReadOnlyMemory<byte> memory = new byte[] { 0, 1, 2, 3, 4 }.AsMemory(1, 3);

        Assert.Equal(CacheKey.DeriveCacheKey(Secret, "a", bytes), CacheKey.DeriveCacheKey(Secret, "a", memory));
    }

    [Fact]
    public void DeriveCacheKey_DefaultParameter_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() => CacheKey.DeriveCacheKey(Secret, default(CacheKeyParameter)));

        Assert.Equal("A parameter is neither text nor bytes. (Parameter 'parameters')", exception.Message);
    }

    [Fact]
    public void DeriveCacheKey_LoneSurrogateBesideBytes_Throws()
    {
        Assert.Throws<EncoderFallbackException>(() => CacheKey.DeriveCacheKey(Secret, "\ud800", new byte[] { 1 }));
    }

    [Fact]
    public void CacheKeyParameter_FromNull_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => (CacheKeyParameter)(string)null!);
        Assert.Throws<ArgumentNullException>(() => (CacheKeyParameter)(byte[])null!);
    }

    [Fact]
    public void DeriveCacheKey_TrailingEmptyParameter_DiffersFromNone()
    {
        Assert.NotEqual(CacheKey.DeriveCacheKey(Secret, "a"), CacheKey.DeriveCacheKey(Secret, "a", ""));
    }

    [Fact]
    public void DeriveCacheKey_AnotherSecret_Differs()
    {
        Assert.NotEqual(CacheKey.DeriveCacheKey(Secret, "a"), CacheKey.DeriveCacheKey(CacheSecret.Development, "a"));
    }

    [Fact]
    public void DeriveCacheKey_NullParameter_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => CacheKey.DeriveCacheKey(Secret, "a", null!));
    }

    [Fact]
    public void DeriveCacheKey_LoneSurrogate_Throws()
    {
        // "\ud800" would otherwise encode as U+FFFD and collide with "�".
        Assert.Throws<EncoderFallbackException>(() => CacheKey.DeriveCacheKey(Secret, "\ud800"));
    }

    [Fact]
    public void FromString_DecodesBase64()
    {
        Assert.Equal(new CacheKey(SequentialBytes), CacheKey.FromString(SequentialBase64));
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHg==")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8g")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8gISIj")]
    public void FromString_NotBase64OfAKey_Throws(string value)
    {
        Assert.Throws<FormatException>(() => CacheKey.FromString(value));
    }

    [Fact]
    public void FromString_Null_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => CacheKey.FromString(null!));
    }

    [Fact]
    public void ToString_IsBase64()
    {
        Assert.Equal(SequentialBase64, new CacheKey(SequentialBytes).ToString());
    }

    [Fact]
    public void ToString_RoundTripsThroughFromString()
    {
        var key = CacheKey.DeriveCacheKey(Secret, "account-by-email", "user@example.com");

        Assert.Equal(key, CacheKey.FromString(key.ToString()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(CacheKey.Length - 1)]
    [InlineData(CacheKey.Length + 1)]
    public void Constructor_WrongLength_Throws(int length)
    {
        Assert.Throws<ArgumentException>(() => new CacheKey(new byte[length]));
    }

    [Fact]
    public void Constructor_CopiesBytes()
    {
        var bytes = new byte[CacheKey.Length];
        var key = new CacheKey(bytes);

        bytes[0] = 1;

        Assert.Equal(default, key);
    }

    [Fact]
    public void Equality_ComparesBytes()
    {
        var key = new CacheKey(SequentialBytes);
        var same = new CacheKey(SequentialBytes);

        Assert.True(same == key);
        Assert.False(same != key);
        Assert.True(same.Equals((object)key));
        Assert.Equal(key.GetHashCode(), same.GetHashCode());
        Assert.NotEqual(default, key);
    }
}

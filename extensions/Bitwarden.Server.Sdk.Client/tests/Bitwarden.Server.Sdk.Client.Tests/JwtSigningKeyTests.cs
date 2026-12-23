using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Bitwarden.Server.Sdk.Client.Tests;

public sealed class JwtSigningKeyTests
{
    private const string EllipticCurveOid = "1.2.840.10045.2.1";
    private const string Ed25519Oid = "1.3.101.112";
    private const string RsaOid = "1.2.840.113549.1.1.1";
    private const string UnsupportedKey = "The signing key is not a PKCS#8 P-256 or RSA private key.";

    [Fact]
    public void FromPkcs8_P256_IsAnEcdsaP256KeyThatSignsES256()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        using var key = JwtSigningKey.FromPkcs8(ecdsa.ExportPkcs8PrivateKey());

        Assert.Equal(JwtSigningKeyType.EcdsaP256, key.Type);
        Assert.Equal("ES256", key.Algorithm);
        Assert.Equal(ecdsa.ExportSubjectPublicKeyInfo(), key.ExportPublicKey());
        Assert.True(ecdsa.VerifyData(Data, Sign(key), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    [Fact]
    public void FromPkcs8_Rsa2048_IsAnRsaKeyThatSignsRS256()
    {
        using var rsa = RSA.Create(2048);

        using var key = JwtSigningKey.FromPkcs8(rsa.ExportPkcs8PrivateKey());

        Assert.Equal(JwtSigningKeyType.Rsa, key.Type);
        Assert.Equal("RS256", key.Algorithm);
        Assert.Equal(rsa.ExportSubjectPublicKeyInfo(), key.ExportPublicKey());
        Assert.True(rsa.VerifyData(Data, Sign(key), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }

    [Fact]
    public void FromPkcs8_P384_IsRefused()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);

        AssertRefused("The signing key is an elliptic curve key on a curve other than P-256.", p384.ExportPkcs8PrivateKey());
    }

    [Fact]
    public void FromPkcs8_Rsa1024_IsRefused()
    {
        using var rsa = RSA.Create(1024);

        AssertRefused("The signing key is an RSA key of fewer than 2048 bits.", rsa.ExportPkcs8PrivateKey());
    }

    [Fact]
    public void FromPkcs8_NotPkcs8_IsRefused() => AssertRefused(UnsupportedKey, [1, 2, 3]);

    /// <summary>
    /// A PKCS#8 value whose named algorithm is unsupported, or whose key isn't one of the algorithm it names.
    /// </summary>
    [Theory]
    [InlineData(Ed25519Oid)]
    [InlineData(EllipticCurveOid)]
    [InlineData(RsaOid)]
    public void FromPkcs8_NoKeyOfASupportedKind_IsRefused(string algorithm)
    {
        var pkcs8 = new Pkcs8PrivateKeyInfo(new Oid(algorithm), algorithmParameters: null, new byte[] { 4, 1, 0 }).Encode();

        AssertRefused(UnsupportedKey, pkcs8);
    }

    /// <summary>
    /// RFC 7517's example P-256 key (appendix A.2), whose thumbprint was computed outside .NET.
    /// </summary>
    [Fact]
    public void KeyId_P256_IsTheRfc7638Thumbprint()
    {
        using var ecdsa = ECDsa.Create(new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = new ECPoint
            {
                X = Base64UrlEncoder.DecodeBytes("MKBCTNIcKUSDii11ySs3526iDZ8AiTo7Tu6KPAqv7D4"),
                Y = Base64UrlEncoder.DecodeBytes("4Etl6SRW2YiLUrN5vfvVHuhp7x8PxltmWWlbbM4IFyM"),
            },
            D = Base64UrlEncoder.DecodeBytes("870MB6gfuTJ4HtUnUvYMyJpr5eUZNP4Bk43bVdj3eAE"),
        });
        using var key = JwtSigningKey.FromPkcs8(ecdsa.ExportPkcs8PrivateKey());

        Assert.Equal("cn-I_WNMClehiVp51i_0VpOENW1upEerA8sEam5hn-s", key.KeyId);
    }

    [Fact]
    public void KeyId_Rsa_IsTheRfc7638Thumbprint()
    {
        using var rsa = RSA.Create(2048);
        var parameters = rsa.ExportParameters(includePrivateParameters: false);
        var members = $$"""{"e":"{{Base64UrlEncoder.Encode(parameters.Exponent)}}","kty":"RSA","n":"{{Base64UrlEncoder.Encode(parameters.Modulus)}}"}""";
        using var key = JwtSigningKey.FromPkcs8(rsa.ExportPkcs8PrivateKey());

        Assert.Equal(Base64UrlEncoder.Encode(SHA256.HashData(Encoding.UTF8.GetBytes(members))), key.KeyId);
    }

    /// <summary>
    /// Two instances of one key: disposing the first, after it has signed, leaves the second able to sign.
    /// </summary>
    [Fact]
    public void Credentials_AnotherInstanceOfTheKeyIsDisposed_StillSign()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var first = JwtSigningKey.FromPkcs8(ecdsa.ExportPkcs8PrivateKey());
        using var second = JwtSigningKey.FromPkcs8(ecdsa.ExportPkcs8PrivateKey());
        Sign(first);

        first.Dispose();

        Assert.True(ecdsa.VerifyData(Data, Sign(second), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    [Fact]
    public void Dispose_DisposesTheKey()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var key = JwtSigningKey.FromPkcs8(ecdsa.ExportPkcs8PrivateKey());

        key.Dispose();

        Assert.Throws<ObjectDisposedException>(() => key.ExportPublicKey());
    }

    private static byte[] Data => "header.payload"u8.ToArray();

    private static byte[] Sign(JwtSigningKey key) =>
        key.Credentials.CryptoProviderFactory.CreateForSigning(key.Credentials.Key, key.Credentials.Algorithm).Sign(Data);

    private static void AssertRefused(string message, byte[] pkcs8) =>
        Assert.Equal(message, Assert.Throws<FormatException>(() => JwtSigningKey.FromPkcs8(pkcs8)).Message);
}

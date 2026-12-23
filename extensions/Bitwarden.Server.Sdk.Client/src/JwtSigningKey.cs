using System.Diagnostics;
using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using Microsoft.IdentityModel.Tokens;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// A private key that signs JWTs, with the algorithm it signs with and the <c>kid</c> that names it.
/// </summary>
internal sealed class JwtSigningKey : IDisposable
{
    private const string EllipticCurveOid = "1.2.840.10045.2.1";
    private const string RsaOid = "1.2.840.113549.1.1.1";
    private const int MinimumRsaBits = 2048;
    private const string UnsupportedKey = "The signing key is not a PKCS#8 P-256 or RSA private key.";

    private readonly AsymmetricAlgorithm _key;

    private JwtSigningKey(ECDsa key)
    {
        _key = key;
        Type = JwtSigningKeyType.EcdsaP256;

        using var publicKey = ECDsa.Create(key.ExportParameters(includePrivateParameters: false));
        Credentials = CreateCredentials(new ECDsaSecurityKey(key), new ECDsaSecurityKey(publicKey));
    }

    private JwtSigningKey(RSA key)
    {
        _key = key;
        Type = JwtSigningKeyType.Rsa;

        Credentials = CreateCredentials(
            new RsaSecurityKey(key),
            new RsaSecurityKey(key.ExportParameters(includePrivateParameters: false)));
    }

    /// <summary>
    /// The kind of key this is.
    /// </summary>
    public JwtSigningKeyType Type { get; }

    /// <summary>
    /// The JWS algorithm this key signs with: <c>ES256</c> or <c>RS256</c>.
    /// </summary>
    public string Algorithm => Type switch
    {
        JwtSigningKeyType.EcdsaP256 => SecurityAlgorithms.EcdsaSha256,
        JwtSigningKeyType.Rsa => SecurityAlgorithms.RsaSha256,
        _ => throw new UnreachableException(),
    };

    /// <summary>
    /// The key's RFC 7638 thumbprint, base64url: its <c>kid</c>.
    /// </summary>
    public string KeyId => Credentials.Key.KeyId;

    /// <summary>
    /// What signs a JWT with this key. Usable until the key is disposed.
    /// </summary>
    public SigningCredentials Credentials { get; }

    /// <summary>
    /// Reads a private key of whichever supported kind it says it is.
    /// </summary>
    /// <param name="pkcs8">The PKCS#8 private key: P-256, or RSA of 2048 bits or more.</param>
    /// <returns>The key.</returns>
    /// <exception cref="FormatException">The value isn't such a key. The message never includes it.</exception>
    public static JwtSigningKey FromPkcs8(ReadOnlyMemory<byte> pkcs8)
    {
        try
        {
            // skipCopy leaves no second copy of the private key in memory.
            var algorithm = Pkcs8PrivateKeyInfo.Decode(pkcs8, out _, skipCopy: true).AlgorithmId.Value;

            return algorithm switch
            {
                EllipticCurveOid => FromEllipticCurve(pkcs8.Span),
                RsaOid => FromRsa(pkcs8.Span),
                _ => throw new FormatException(UnsupportedKey),
            };
        }
        catch (CryptographicException)
        {
            throw new FormatException(UnsupportedKey);
        }
    }

    /// <summary>
    /// The public half, as SubjectPublicKeyInfo.
    /// </summary>
    public byte[] ExportPublicKey() => _key.ExportSubjectPublicKeyInfo();

    /// <inheritdoc />
    public void Dispose() => _key.Dispose();

    private static JwtSigningKey FromEllipticCurve(ReadOnlySpan<byte> pkcs8)
    {
        var ecdsa = ECDsa.Create();

        try
        {
            ecdsa.ImportPkcs8PrivateKey(pkcs8, out _);

            if (ecdsa.ExportParameters(includePrivateParameters: false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value)
            {
                throw new FormatException("The signing key is an elliptic curve key on a curve other than P-256.");
            }

            return new JwtSigningKey(ecdsa);
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }

    private static JwtSigningKey FromRsa(ReadOnlySpan<byte> pkcs8)
    {
        var rsa = RSA.Create();

        try
        {
            rsa.ImportPkcs8PrivateKey(pkcs8, out _);

            if (rsa.KeySize < MinimumRsaBits)
            {
                throw new FormatException("The signing key is an RSA key of fewer than 2048 bits.");
            }

            return new JwtSigningKey(rsa);
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }

    private SigningCredentials CreateCredentials(SecurityKey privateKey, SecurityKey publicKey)
    {
        privateKey.KeyId = Base64UrlEncoder.Encode(JsonWebKeyConverter.ConvertFromSecurityKey(publicKey).ComputeJwkThumbprint());

        // Each instance signs with its own factory, and caches nothing: the default factory caches a signer per key
        // thumbprint, which would outlive this instance's key once it is disposed.
        return new SigningCredentials(privateKey, Algorithm)
        {
            CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false },
        };
    }
}

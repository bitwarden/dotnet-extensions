namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// The kinds of private key a <see cref="JwtSigningKey"/> can hold.
/// </summary>
internal enum JwtSigningKeyType
{
    /// <summary>
    /// An elliptic curve key on P-256, which signs ES256.
    /// </summary>
    EcdsaP256,

    /// <summary>
    /// An RSA key of 2048 bits or more, which signs RS256.
    /// </summary>
    Rsa,
}

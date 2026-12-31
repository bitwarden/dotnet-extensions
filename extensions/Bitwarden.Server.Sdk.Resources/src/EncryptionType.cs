namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// The encryption types a value may name, by name or by number.
/// </summary>
// Keep every name, even one a check refuses: names joined by a comma combine their numbers, so 3 | 4 is 7.
internal enum EncryptionType : byte
{
    AesCbc256_B64 = 0,
    AesCbc256_HmacSha256_B64 = 2,
    CoseEncrypt0B64 = 7,
    Rsa2048_OaepSha256_B64 = 3,
    Rsa2048_OaepSha1_B64 = 4,
    Rsa2048_OaepSha256_HmacSha256_B64 = 5,
    Rsa2048_OaepSha1_HmacSha256_B64 = 6,
}

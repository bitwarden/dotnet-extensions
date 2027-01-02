namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Checks that a string has an RSA encryption type and the base64 pieces that type calls for, or is a base64 tagged
/// COSE_Encrypt with no type.
/// </summary>
/// <remarks>
/// A port of the server's <c>Bit.Core.Utilities.UnsignedSharedKeyAttribute</c>, which must accept exactly what the
/// server accepts. Nothing is decapsulated.
/// </remarks>
internal sealed class UnsignedSharedKeyFormat : IUnsignedSharedKeyFormat
{
    // The server's limit: a COSE_Encrypt to its post-quantum key type is about 2,500 characters.
    private const int MaxLength = 10_000;
    private const int CoseEncryptHeaderChars = 4;

    // CBOR tag 96, then an array of four: the start of a tagged COSE_Encrypt (RFC 9052 §5.1).
    private static readonly byte[] CoseEncryptHeader = [0xD8, 0x60, 0x84];

    /// <summary>
    /// Each type's pieces and the decoded length of each.
    /// </summary>
    private static readonly Dictionary<EncryptionType, int[]> Pieces = new()
    {
        [EncryptionType.Rsa2048_OaepSha256_B64] = [EncryptedPieces.AnyLength],
        [EncryptionType.Rsa2048_OaepSha1_B64] = [EncryptedPieces.AnyLength],
        [EncryptionType.Rsa2048_OaepSha256_HmacSha256_B64] = [EncryptedPieces.AnyLength, EncryptedPieces.AnyLength],
        [EncryptionType.Rsa2048_OaepSha1_HmacSha256_B64] = [EncryptedPieces.AnyLength, EncryptedPieces.AnyLength],
    };

    /// <inheritdoc />
    public bool IsWellFormed(string value) => IsWellFormedCore(value);

    private static bool IsWellFormedCore(ReadOnlySpan<char> value)
    {
        if (value.Length > MaxLength)
        {
            return false;
        }

        return EncryptedPieces.TrySplitBy(value, '.', out var header, out var rest)
            ? EncryptedPieces.IsValidPrefixed(header, rest, Pieces)
            : IsCoseEncrypt(rest);
    }

    private static bool IsCoseEncrypt(ReadOnlySpan<char> piece)
    {
        if (piece.Length <= CoseEncryptHeaderChars || !EncryptedPieces.IsValidPiece(piece, EncryptedPieces.AnyLength))
        {
            return false;
        }

        Span<byte> header = stackalloc byte[CoseEncryptHeader.Length];
        return Convert.TryFromBase64Chars(piece[..CoseEncryptHeaderChars], header, out var written)
            && written == CoseEncryptHeader.Length
            && header.SequenceEqual(CoseEncryptHeader);
    }
}

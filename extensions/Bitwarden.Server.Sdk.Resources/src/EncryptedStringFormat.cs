using System.Buffers.Text;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Checks that a string has a known encryption type, the pieces that type calls for, and padded base64 in each.
/// </summary>
/// <remarks>
/// A port of the server's <c>Bit.Core.Utilities.EncryptedStringAttribute</c>, which must accept exactly what the
/// server accepts. Nothing is decrypted.
/// </remarks>
internal sealed class EncryptedStringFormat : IEncryptedStringFormat
{
    private const int IvBytes = 16;
    private const int MacBytes = 32;
    private const int AnyLength = -1;

    // CBOR tag 96, then an array of four: the start of a tagged COSE_Encrypt (RFC 9052 §5.1).
    private static readonly byte[] CoseEncryptHeader = [0xD8, 0x60, 0x84];
    private const int CoseEncryptHeaderChars = 4;

    private const string Base64Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    // An encrypted string may name its type by name or by number.
    private enum EncryptionType : byte
    {
        AesCbc256_B64 = 0,
        AesCbc256_HmacSha256_B64 = 2,
        CoseEncrypt0B64 = 7,
        [Obsolete("PM-29656 - Should probably be removed as it is not known to exist in the real world")]
        Rsa2048_OaepSha256_B64 = 3,
        Rsa2048_OaepSha1_B64 = 4,
        [Obsolete("PM-29656 - Should probably be removed as it is not known to exist in the real world")]
        Rsa2048_OaepSha256_HmacSha256_B64 = 5,
        [Obsolete("PM-29656 - Should probably be removed as it is not known to exist in the real world")]
        Rsa2048_OaepSha1_HmacSha256_B64 = 6,
    }

    /// <summary>
    /// Each type's pieces and the decoded length of each.
    /// </summary>
    // The server still accepts the obsolete types.
#pragma warning disable CS0618
    private static readonly Dictionary<EncryptionType, int[]> Pieces = new()
    {
        [EncryptionType.AesCbc256_B64] = [IvBytes, AnyLength],
        [EncryptionType.AesCbc256_HmacSha256_B64] = [IvBytes, AnyLength, MacBytes],
        [EncryptionType.CoseEncrypt0B64] = [AnyLength],
        [EncryptionType.Rsa2048_OaepSha256_B64] = [AnyLength],
        [EncryptionType.Rsa2048_OaepSha1_B64] = [AnyLength],
        [EncryptionType.Rsa2048_OaepSha256_HmacSha256_B64] = [AnyLength, AnyLength],
        [EncryptionType.Rsa2048_OaepSha1_HmacSha256_B64] = [AnyLength, AnyLength],
    };
#pragma warning restore CS0618

    /// <inheritdoc />
    public bool IsWellFormed(string value) => IsWellFormedCore(value);

    private static bool IsWellFormedCore(ReadOnlySpan<char> value)
    {
        if (!TrySplitBy(value, '.', out var header, out var rest))
        {
            // With no type, a value is a COSE_Encrypt or a legacy form, told apart by its number of pieces.
            if (rest.Count('|') == 0 && IsCoseEncrypt(rest))
            {
                return true;
            }

            return ValidatePieces(rest, rest.Count('|') == 2
                ? Pieces[EncryptionType.AesCbc256_HmacSha256_B64]
                : Pieces[EncryptionType.AesCbc256_B64]);
        }

        if (!byte.TryParse(header, out var number))
        {
            return Enum.TryParse<EncryptionType>(header, out var named)
                && Pieces.TryGetValue(named, out var namedPieces)
                && ValidatePieces(rest, namedPieces);
        }

        return Pieces.TryGetValue((EncryptionType)number, out var expected) && ValidatePieces(rest, expected);
    }

    private static bool ValidatePieces(ReadOnlySpan<char> encrypted, ReadOnlySpan<int> lengths)
    {
        var rest = encrypted;

        for (var i = 0; i < lengths.Length; i++)
        {
            if (i == lengths.Length - 1)
            {
                return IsValidPiece(rest, lengths[i]) && rest.IndexOf('|') == -1;
            }

            if (!TrySplitBy(rest, '|', out var piece, out rest) || !IsValidPiece(piece, lengths[i]))
            {
                return false;
            }
        }

        return rest.IndexOf('|') == -1;
    }

    private static bool IsCoseEncrypt(ReadOnlySpan<char> piece)
    {
        if (piece.Length <= CoseEncryptHeaderChars || !IsValidPiece(piece, AnyLength))
        {
            return false;
        }

        Span<byte> header = stackalloc byte[CoseEncryptHeader.Length];
        return Convert.TryFromBase64Chars(piece[..CoseEncryptHeaderChars], header, out var written)
            && written == CoseEncryptHeader.Length
            && header.SequenceEqual(CoseEncryptHeader);
    }

    private static bool IsValidPiece(ReadOnlySpan<char> piece, int length) =>
        !piece.IsEmpty && IsValidBase64Permissive(piece) && (length == AnyLength || DecodedLength(piece) == length);

    private static int DecodedLength(ReadOnlySpan<char> piece)
    {
        var padding = piece[^1] == '=' ? (piece[^2] == '=' ? 2 : 1) : 0;
        return piece.Length / 4 * 3 - padding;
    }

    /// <summary>
    /// Whether a piece is padded base64, accepting padding bits that aren't zero.
    /// </summary>
    private static bool IsValidBase64Permissive(ReadOnlySpan<char> value)
    {
        if (value.IsEmpty || value.Length % 4 != 0)
        {
            return false;
        }

        var padding = value[^1] == '=' ? (value[^2] == '=' ? 2 : 1) : 0;
        if (padding == 0)
        {
            return Base64.IsValid(value);
        }

        var last = value[value.Length - padding - 1];
        var bits = Base64Chars.IndexOf(last);
        if (bits < 0)
        {
            return false;
        }

        var meaningful = bits & (padding == 2 ? 0b110000 : 0b111100);
        if (meaningful == bits)
        {
            return Base64.IsValid(value);
        }

        if (value.Length > 4 && !Base64.IsValid(value[..^4]))
        {
            return false;
        }

        Span<char> canonical = stackalloc char[4];
        value[^4..].CopyTo(canonical);
        canonical[4 - padding - 1] = Base64Chars[meaningful];
        return Base64.IsValid(canonical);
    }

    private static bool TrySplitBy(ReadOnlySpan<char> input, char separator, out ReadOnlySpan<char> chunk, out ReadOnlySpan<char> rest)
    {
        var index = input.IndexOf(separator);
        if (index == -1)
        {
            chunk = default;
            rest = input;
            return false;
        }

        chunk = input[..index];
        rest = input[(index + 1)..];
        return true;
    }
}

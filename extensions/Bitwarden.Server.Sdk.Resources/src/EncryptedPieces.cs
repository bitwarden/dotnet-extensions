using System.Buffers.Text;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Checks the <c>{type}.{piece}|{piece}</c> layout that encrypted strings and unsigned shared keys share.
/// </summary>
internal static class EncryptedPieces
{
    /// <summary>
    /// The length of a piece that may decode to any number of bytes.
    /// </summary>
    internal const int AnyLength = -1;

    private const string Base64Chars = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";

    /// <summary>
    /// Whether <paramref name="rest"/> has the pieces that <paramref name="required"/> gives the type
    /// <paramref name="header"/> names.
    /// </summary>
    internal static bool IsValidPrefixed(
        ReadOnlySpan<char> header,
        ReadOnlySpan<char> rest,
        Dictionary<EncryptionType, int[]> required)
    {
        if (!byte.TryParse(header, out var number))
        {
            return Enum.TryParse<EncryptionType>(header, out var named)
                && required.TryGetValue(named, out var namedLengths)
                && ValidatePieces(rest, namedLengths);
        }

        return required.TryGetValue((EncryptionType)number, out var lengths) && ValidatePieces(rest, lengths);
    }

    internal static bool ValidatePieces(ReadOnlySpan<char> encrypted, ReadOnlySpan<int> lengths)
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

    internal static bool IsValidPiece(ReadOnlySpan<char> piece, int length) =>
        !piece.IsEmpty && IsValidBase64Permissive(piece) && (length == AnyLength || DecodedLength(piece) == length);

    internal static bool TrySplitBy(ReadOnlySpan<char> input, char separator, out ReadOnlySpan<char> chunk, out ReadOnlySpan<char> rest)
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
}

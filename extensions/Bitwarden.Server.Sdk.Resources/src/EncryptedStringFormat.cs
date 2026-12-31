namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Checks that a string has a symmetric encryption type, the pieces that type calls for, and padded base64 in each.
/// </summary>
/// <remarks>
/// A port of the server's <c>Bit.Core.Utilities.EncryptedStringAttribute</c>, which must accept exactly what the
/// server accepts. Nothing is decrypted.
/// </remarks>
internal sealed class EncryptedStringFormat : IEncryptedStringFormat
{
    private const int IvBytes = 16;
    private const int MacBytes = 32;

    /// <summary>
    /// Each type's pieces and the decoded length of each.
    /// </summary>
    private static readonly Dictionary<EncryptionType, int[]> Pieces = new()
    {
        [EncryptionType.AesCbc256_B64] = [IvBytes, EncryptedPieces.AnyLength],
        [EncryptionType.AesCbc256_HmacSha256_B64] = [IvBytes, EncryptedPieces.AnyLength, MacBytes],
        [EncryptionType.CoseEncrypt0B64] = [EncryptedPieces.AnyLength],
    };

    /// <inheritdoc />
    public bool IsWellFormed(string value) => IsWellFormedCore(value);

    private static bool IsWellFormedCore(ReadOnlySpan<char> value)
    {
        if (EncryptedPieces.TrySplitBy(value, '.', out var header, out var rest))
        {
            return EncryptedPieces.IsValidPrefixed(header, rest, Pieces);
        }

        // With no type, a value is a legacy form, told apart by its number of pieces.
        return EncryptedPieces.ValidatePieces(rest, rest.Count('|') == 2
            ? Pieces[EncryptionType.AesCbc256_HmacSha256_B64]
            : Pieces[EncryptionType.AesCbc256_B64]);
    }
}

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Checks whether a string is shaped like an encrypted string, without decrypting it.
/// </summary>
public interface IEncryptedStringFormat
{
    /// <summary>
    /// Whether <paramref name="value"/> is shaped like an encrypted string.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>True when it is; false for any other value.</returns>
    bool IsWellFormed(string value);
}

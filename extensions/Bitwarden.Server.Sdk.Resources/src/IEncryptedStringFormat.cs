namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Whether a string is shaped like an encrypted string, the check <see cref="EncryptedAttribute.WellFormed"/> makes.
/// </summary>
/// <remarks>
/// Only the shape is checked: nothing is decrypted. The service host registers the server's own check; a package that
/// owns the format can register another in its place.
/// </remarks>
public interface IEncryptedStringFormat
{
    /// <summary>
    /// Whether <paramref name="value"/> is shaped like an encrypted string.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>Whether it is; false for anything that is not, never an exception.</returns>
    bool IsWellFormed(string value);
}

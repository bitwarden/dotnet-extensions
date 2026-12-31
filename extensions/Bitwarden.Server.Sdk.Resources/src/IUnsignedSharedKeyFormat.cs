namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Checks whether a string is shaped like an unsigned shared key, a key encapsulated to a public key, without
/// decapsulating it.
/// </summary>
public interface IUnsignedSharedKeyFormat
{
    /// <summary>
    /// Whether <paramref name="value"/> is shaped like an unsigned shared key.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns>True when it is; false for any other value.</returns>
    bool IsWellFormed(string value);
}

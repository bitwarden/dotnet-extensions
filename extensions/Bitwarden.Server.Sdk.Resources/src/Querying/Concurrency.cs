using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Refuses a write made against a version of a resource that has since moved on.
/// </summary>
public static class Concurrency
{
    /// <summary>
    /// Refuses the write unless the caller's version matches the stored one.
    /// </summary>
    /// <param name="sent">The version the caller sent, or null to skip the check.</param>
    /// <param name="stored">The stored version.</param>
    /// <exception cref="ConflictException">It has changed since the caller read it.</exception>
    public static void Require(string? sent, int stored)
    {
        if (sent is not null && sent != stored.ToString(System.Globalization.CultureInfo.InvariantCulture))
        {
            throw new ConflictException();
        }
    }
}

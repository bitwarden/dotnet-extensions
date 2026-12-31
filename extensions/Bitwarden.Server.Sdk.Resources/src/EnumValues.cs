using System.Text.Json;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// How an enumeration's members appear on the wire.
/// </summary>
/// <remarks>
/// The API standards require an enumerated value in upper snake case.
/// </remarks>
public static class EnumValues
{
    /// <summary>
    /// The policy every enumerated value is published under.
    /// </summary>
    public static readonly JsonNamingPolicy Naming = JsonNamingPolicy.SnakeCaseUpper;

    /// <summary>
    /// The published values of an enumeration, ordered by each member's underlying value.
    /// </summary>
    /// <param name="type">The enumeration.</param>
    public static string[] Of(Type type) => [.. Enum.GetNames(type).Select(Naming.ConvertName)];

    /// <summary>
    /// Whether a value on the wire names a member of an enumeration.
    /// </summary>
    /// <param name="type">The enumeration.</param>
    /// <param name="value">The value as the caller sent it.</param>
    public static bool Recognises(Type type, string value) => TryParse(type, value, out _);

    /// <summary>
    /// Reads a value on the wire back into the member it names.
    /// </summary>
    /// <param name="type">The enumeration.</param>
    /// <param name="value">The value as the caller sent it.</param>
    /// <param name="member">The member, when the value names one.</param>
    /// <returns>Whether the value names a member.</returns>
    /// <remarks>
    /// Matched against the published names. Stripping underscores to parse the text would misread a
    /// member whose own name has one, such as <c>User_LoggedIn</c>.
    /// </remarks>
    public static bool TryParse(Type type, string value, out object? member)
    {
        foreach (var name in Enum.GetNames(type))
        {
            if (string.Equals(Naming.ConvertName(name), value, StringComparison.OrdinalIgnoreCase))
            {
                member = Enum.Parse(type, name);
                return true;
            }
        }

        member = null;
        return false;
    }
}

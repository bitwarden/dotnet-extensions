using System.Text;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Finds the words in a .NET name.
/// </summary>
internal static class PascalCaseWords
{
    /// <summary>
    /// Puts a separator between the words of a name, leaving a run of capitals as one word.
    /// </summary>
    public static string Separate(string name, char separator)
    {
        var builder = new StringBuilder(name.Length + 4);

        for (var position = 0; position < name.Length; position++)
        {
            var current = name[position];

            // A boundary sits before an upper-case letter that follows a lower-case one or a digit
            // ("ApiKey"), and before the last upper-case letter of a run that begins a new word
            // ("SsoConfig" rather than "s-s-o-config").
            var followsLower = position > 0 && (char.IsLower(name[position - 1]) || char.IsDigit(name[position - 1]));
            var endsAcronym = position > 0 && position + 1 < name.Length
                && char.IsUpper(name[position - 1]) && char.IsUpper(current) && char.IsLower(name[position + 1]);

            if (char.IsUpper(current) && (followsLower || endsAcronym))
            {
                builder.Append(separator);
            }

            builder.Append(current);
        }

        return builder.ToString();
    }
}

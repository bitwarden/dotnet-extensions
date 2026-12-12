using System.Data.Common;

namespace Bitwarden.Server.Sdk.Database.Testing.Tool;

/// <summary>
/// Removes a database's credentials from text before it's published in a pull request comment, where
/// an exception that echoes the connection string would otherwise expose them.
/// </summary>
internal static class ConnectionStringRedactor
{
    internal const string Placeholder = "***";

    // The keys drivers accept for a password: SqlClient, Npgsql and MySqlConnector all take both.
    private static readonly string[] s_secretKeys = ["Password", "Pwd"];

    /// <summary>
    /// Replaces <paramref name="connectionString"/> wherever it appears in <paramref name="text"/>, and,
    /// when <paramref name="includePassword"/> is set, its password on its own too. The password is
    /// replaced separately because an error may echo only part of the connection string, or the
    /// driver's own rewrite of it.
    /// </summary>
    /// <param name="text">The text to publish.</param>
    /// <param name="connectionString">The connection string to remove.</param>
    /// <param name="includePassword">
    /// Whether to replace the password wherever it appears. Leave it off for a database created for
    /// the run: its password is a container default such as <c>postgres</c>, which is common in
    /// output, and isn't a secret.
    /// </param>
    public static string Redact(string text, string connectionString, bool includePassword)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(connectionString))
        {
            return text;
        }

        var redacted = text.Replace(connectionString, Placeholder, StringComparison.Ordinal);
        if (!includePassword)
        {
            return redacted;
        }

        foreach (var secret in Secrets(connectionString))
        {
            redacted = redacted.Replace(secret, Placeholder, StringComparison.Ordinal);
        }

        return redacted;
    }

    private static IEnumerable<string> Secrets(string connectionString)
    {
        var builder = new DbConnectionStringBuilder();
        try
        {
            builder.ConnectionString = connectionString;
        }
        catch (ArgumentException)
        {
            // Not parseable, so the whole string, already replaced, is all there is to remove.
            yield break;
        }

        foreach (var key in s_secretKeys)
        {
            if (builder.TryGetValue(key, out var value) && value is string { Length: > 0 } secret)
            {
                yield return secret;
            }
        }
    }
}

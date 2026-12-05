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
    /// Replaces <paramref name="connectionString"/>, and its password on its own, wherever they appear
    /// in <paramref name="text"/>. The password is replaced separately because an error may echo only
    /// part of the connection string, or the driver's own rewrite of it.
    /// </summary>
    public static string Redact(string text, string connectionString)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(connectionString))
        {
            return text;
        }

        var redacted = text.Replace(connectionString, Placeholder, StringComparison.Ordinal);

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

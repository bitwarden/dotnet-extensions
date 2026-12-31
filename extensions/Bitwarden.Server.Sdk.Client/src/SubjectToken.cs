using Bitwarden.Server.Sdk.Context;

namespace Bitwarden.Server.Sdk.Client;

/// <summary>
/// A token that proves whom a call is for, and which kind it is.
/// </summary>
/// <param name="Value">The encoded token.</param>
/// <param name="Type">
/// <see cref="ContextToken.AccessTokenType"/> or <see cref="ContextToken.TokenType"/>: the token exchange's
/// <c>subject_token_type</c>.
/// </param>
public sealed record SubjectToken(string Value, string Type)
{
    /// <summary>
    /// The token's kind, without its value.
    /// </summary>
    public override string ToString() => Type;
}

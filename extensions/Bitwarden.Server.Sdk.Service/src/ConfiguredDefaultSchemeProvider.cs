using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.Service;

/// <summary>
/// The authentication schemes, with no default scheme but the one <see cref="AuthenticationOptions.DefaultScheme"/>
/// names.
/// </summary>
/// <remarks>
/// ASP.NET Core makes a lone registered scheme the default when none is configured. A service that clears its default
/// scheme, because it verifies no token, would otherwise still have the bearer scheme read every request. The
/// framework's own way to turn that off is a process-wide <see cref="AppContext"/> switch, which would also change every
/// other host in the process. This keeps the choice to the service's own container. Each default falls back as
/// ASP.NET Core's own provider's does, with the configured default scheme in place of the chosen one.
/// </remarks>
internal sealed class ConfiguredDefaultSchemeProvider(IOptions<AuthenticationOptions> options)
    : AuthenticationSchemeProvider(options)
{
    private readonly AuthenticationOptions _options = options.Value;

    /// <inheritdoc />
    public override Task<AuthenticationScheme?> GetDefaultAuthenticateSchemeAsync() =>
        Named(_options.DefaultAuthenticateScheme ?? _options.DefaultScheme);

    /// <inheritdoc />
    public override Task<AuthenticationScheme?> GetDefaultChallengeSchemeAsync() =>
        Named(_options.DefaultChallengeScheme ?? _options.DefaultScheme);

    /// <inheritdoc />
    /// <remarks>
    /// As ASP.NET Core's own, the challenge scheme when no forbid scheme is configured.
    /// </remarks>
    public override Task<AuthenticationScheme?> GetDefaultForbidSchemeAsync() =>
        _options.DefaultForbidScheme is { } name ? GetSchemeAsync(name) : GetDefaultChallengeSchemeAsync();

    /// <inheritdoc />
    public override Task<AuthenticationScheme?> GetDefaultSignInSchemeAsync() =>
        Named(_options.DefaultSignInScheme ?? _options.DefaultScheme);

    /// <inheritdoc />
    /// <remarks>
    /// As ASP.NET Core's own, the sign-in scheme when no sign-out scheme is configured.
    /// </remarks>
    public override Task<AuthenticationScheme?> GetDefaultSignOutSchemeAsync() =>
        _options.DefaultSignOutScheme is { } name ? GetSchemeAsync(name) : GetDefaultSignInSchemeAsync();

    private Task<AuthenticationScheme?> Named(string? name) =>
        name is null ? Task.FromResult<AuthenticationScheme?>(null) : GetSchemeAsync(name);
}

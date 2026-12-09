using System.Globalization;
using System.Net;
using System.Net.Sockets;
using Bitwarden.Server.Sdk.Environment;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.RateLimiting;

/// <summary>
/// Counts requests against <see cref="IpRateLimitOptions"/> and refuses those over a limit.
/// </summary>
internal sealed class IpRateLimiting
{
    private const string PeriodForm = "a whole number without a leading zero or spaces, then s (seconds), m (minutes), h (hours) or d (days) in lower case, for example 1m, for a period of at most 365 days";

    // A fixed window longer than a year limits nothing a shorter one doesn't, and the bound keeps every period well
    // within what a TimeSpan, a window's end and a Redis expiry can hold.
    private static readonly TimeSpan LongestPeriod = TimeSpan.FromDays(365);

    private readonly IpRateLimitOptions _options;
    private readonly bool _enabled;
    private readonly IpRateLimitRules _rules;
    private readonly List<IPNetwork> _whitelist;
    private readonly List<string> _endpointWhitelist;
    private readonly ILogger<IpRateLimiting> _logger;
    private readonly IIpRateLimitRefusal _refusal;
    private readonly IRateLimitCounters _counters;

    public IpRateLimiting(
        IOptions<IpRateLimitOptions> options,
        IBitwardenEnvironment environment,
        IIpRateLimitRefusal refusal,
        IRateLimitCounters counters,
        ILogger<IpRateLimiting> logger)
    {
        _options = options.Value;
        _counters = counters;
        _refusal = refusal;
        _logger = logger;
        _rules = new IpRateLimitRules(_options.GeneralRules, _options.EnableEndpointRateLimiting);
        _enabled = _options.Enabled && !environment.SelfHosted && _rules.Any;
        _whitelist = [.. _options.IpWhitelist.Select(Network)];
        _endpointWhitelist = [.. _options.EndpointWhitelist.Select(endpoint => endpoint.Trim().ToLowerInvariant())];
    }

    public bool Enabled => _enabled;

    /// <summary>
    /// Counts the request against every rule that applies to it, and returns the limit it is over, or null.
    /// </summary>
    public async Task<IpRateLimitCount?> CountAsync(HttpContext http)
    {
        if (!_enabled || http.Connection.RemoteIpAddress is not { } address)
        {
            return null;
        }

        address = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

        if (_whitelist.Any(network => network.Contains(address)))
        {
            return null;
        }

        var verb = http.Request.Method.ToLowerInvariant();
        var path = Normalized(http.Request.Path.Value);

        if (_endpointWhitelist.Any(endpoint => Matches(endpoint, $"{verb}:{path}") || Matches(endpoint, $"*:{path}")))
        {
            return null;
        }

        // A request the limiter can't resolve to a single grant (none, or the key repeated, which the endpoint's binder
        // reads as its first) counts against a rule naming grants, as a rule without grants would count it.
        var grant = _rules.NamesGrants(http.Request.Method, http.Request.Path.Value) ? await GrantAsync(http) : null;

        return await _rules.CountAsync(_counters, address.ToString(), http.Request.Method, http.Request.Path.Value, grant, http.RequestAborted);
    }

    /// <summary>
    /// Refuses the request: the configured status, <c>Retry-After</c>, and the sentence, in the body the service's
    /// <see cref="IIpRateLimitRefusal"/> writes (the platform's error document unless it registers another).
    /// </summary>
    public Task RefuseAsync(HttpContext http, IpRateLimitCount exceeded)
    {
        _logger.LogInformation(
            "Refused a request to {Path}: over the limit of {Limit} per {Period}.", http.Request.Path, exceeded.Rule.Limit, exceeded.Rule.Period);

        http.Response.StatusCode = _options.HttpStatusCode;
        http.Response.Headers.RetryAfter = ((int)Math.Ceiling(exceeded.Period.TotalSeconds)).ToString(CultureInfo.InvariantCulture);

        return _refusal.WriteAsync(http, $"Slow down! Too many requests. Try again in {exceeded.Rule.Period}.");
    }

    /// <summary>
    /// The request's path as rules are matched against it: lower case, each run of slashes one slash, and no
    /// trailing slash. Endpoint routing serves <c>/connect/token/</c> as <c>/connect/token</c>, so the limiter
    /// counts every spelling routing treats as the same endpoint against the same rules; a spelling routing
    /// doesn't serve is answered 404 whether counted or not.
    /// </summary>
    internal static string Normalized(string? path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return "/";
        }

        var builder = new System.Text.StringBuilder(path.Length);

        foreach (var character in path)
        {
            if (character == '/' && builder.Length > 0 && builder[^1] == '/')
            {
                continue;
            }

            builder.Append(char.ToLowerInvariant(character));
        }

        if (builder.Length > 1 && builder[^1] == '/')
        {
            builder.Length--;
        }

        return builder.ToString();
    }

    /// <summary>
    /// A pattern where <c>*</c> stands for any run of characters and <c>?</c> for any one, matched whole.
    /// </summary>
    internal static bool Matches(string pattern, string value)
    {
        var patternIndex = 0;
        var valueIndex = 0;
        var lastStar = -1;
        var resumeAt = 0;

        while (valueIndex < value.Length)
        {
            // The wildcard first: a '*' in the value must not be taken for the pattern's own '*'.
            if (patternIndex < pattern.Length && pattern[patternIndex] == '*')
            {
                lastStar = patternIndex++;
                resumeAt = valueIndex;
            }
            else if (patternIndex < pattern.Length && (pattern[patternIndex] == '?' || pattern[patternIndex] == value[valueIndex]))
            {
                patternIndex++;
                valueIndex++;
            }
            else if (lastStar >= 0)
            {
                // The last star takes one more character, and matching resumes after it.
                patternIndex = lastStar + 1;
                valueIndex = ++resumeAt;
            }
            else
            {
                return false;
            }
        }

        while (patternIndex < pattern.Length && pattern[patternIndex] == '*')
        {
            patternIndex++;
        }

        return patternIndex == pattern.Length;
    }

    /// <summary>
    /// A rule's period text: <c>1s</c>, <c>1m</c>, <c>60m</c>, <c>1h</c>, <c>1d</c>, at most 365 days. Strict: no
    /// spaces, sign or leading zero, and the unit in lower case.
    /// </summary>
    internal static TimeSpan Period(string text)
    {
        var unit = text.Length < 2 ? TimeSpan.Zero : text[^1] switch
        {
            's' => TimeSpan.FromSeconds(1),
            'm' => TimeSpan.FromMinutes(1),
            'h' => TimeSpan.FromHours(1),
            'd' => TimeSpan.FromDays(1),
            _ => TimeSpan.Zero,
        };

        if (unit == TimeSpan.Zero
            || text[0] == '0'
            || !int.TryParse(text.AsSpan(0, text.Length - 1), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || count > LongestPeriod.Ticks / unit.Ticks)
        {
            throw new InvalidOperationException($"'{text}' is not a rate limit period. Write {PeriodForm}.");
        }

        return TimeSpan.FromTicks(unit.Ticks * count);
    }

    /// <summary>
    /// The single grant the request's form names, or null when it names none or more than one.
    /// </summary>
    private static async Task<string?> GrantAsync(HttpContext http)
    {
        if (!http.Request.HasFormContentType)
        {
            return null;
        }

        // Buffered, so the endpoint reads the same form after this.
        http.Request.EnableBuffering();
        IFormCollection form;
        try
        {
            form = await http.Request.ReadFormAsync(http.RequestAborted);
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException)
        {
            // A form the server will not read (over its form limits, or cut short) names no grant, and counts; the
            // endpoint answers it. A refused body (BadHttpRequestException) is an IOException.
            return null;
        }
        finally
        {
            http.Request.Body.Position = 0;
        }

        // Exactly one value, or none the limiter can trust: StringValues.ToString() would join a
        // repeated key's values ("password,password"), which names no grant any rule lists.
        return form["grant_type"] is { Count: 1 } values ? values[0] : null;
    }

    /// <summary>
    /// An <see cref="IpRateLimitOptions.IpWhitelist"/> entry: an address, or a network in CIDR (Classless Inter-Domain
    /// Routing) notation. Strict: an IPv4 address is the four decimal octets it parses to; an IPv6 address has no
    /// brackets, port or zone, and doesn't carry an IPv4 address; a prefix length has no sign, spaces or leading zero;
    /// and a network's address has no bits set past its prefix.
    /// </summary>
    private static IPNetwork Network(string text)
    {
        var slash = text.IndexOf('/');
        var addressText = slash < 0 ? text : text[..slash];

        // IPAddress.TryParse also reads legacy IPv4 forms ("10" as 0.0.0.10, "010.0.0.0" as 8.0.0.0), which would
        // whitelist an address the operator didn't write: an IPv4 entry must be the four decimal octets it parses to.
        // It reads IPv6 loosely too: "[2001:db8::1]:443" drops the port, "2001:db8::1%eth0" the zone, and
        // "::ffff:10.0.0.1" is an entry no client matches, as a client's IPv4 address carried in IPv6 is counted as IPv4.
        if (IPAddress.TryParse(addressText, out var address)
            && (address.AddressFamily == AddressFamily.InterNetwork
                ? address.ToString() == addressText
                : !address.IsIPv4MappedToIPv6 && addressText.AsSpan().IndexOfAny('[', '%') < 0))
        {
            if (slash < 0)
            {
                return new IPNetwork(address, address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);
            }

            var prefixText = text[(slash + 1)..];

            if (int.TryParse(prefixText, NumberStyles.None, CultureInfo.InvariantCulture, out var prefixLength)
                && prefixLength.ToString(CultureInfo.InvariantCulture) == prefixText
                && IPNetwork.TryParse(text, out var network)
                // IPNetwork.TryParse clears the bits past the prefix, so "10.0.0.1/8" would whitelist all of 10.0.0.0/8.
                && network.BaseAddress.Equals(address))
            {
                return network;
            }
        }

        throw new InvalidOperationException(
            $"'{text}' in IpRateLimitOptions:IpWhitelist is neither an IP address nor a network in CIDR (Classless Inter-Domain Routing) notation. "
            + "Write an IPv4 address as four decimal numbers (10.0.0.1), never mapped into IPv6; an IPv6 address without brackets, port or "
            + "zone (2001:db8::1); or a network as its first address, a slash and a prefix length (10.0.0.0/8).");
    }
}

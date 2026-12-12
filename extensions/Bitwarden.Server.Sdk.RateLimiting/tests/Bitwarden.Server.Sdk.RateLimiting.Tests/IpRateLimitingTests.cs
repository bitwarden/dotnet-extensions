using System.Net;
using System.Text;
using System.Text.Json;
using Bitwarden.Server.Sdk.Environment;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Bitwarden.Server.Sdk.RateLimiting.Tests;

// IpRateLimitOptions as AspNetCoreRateLimit 5.0 reads them, with EnableEndpointRateLimiting: per address and
// endpoint, the most restrictive matching rule for each period counted, a 429 with its sentence, off when self-hosted.
public sealed class IpRateLimitingTests
{
    private static readonly IPAddress Browser = IPAddress.Parse("203.0.113.9");

    [Fact]
    public async Task OverTheLimit_RefusedWithStatusSentenceAndRetryAfter()
    {
        var limits = Limits(Rule("post:/connect/token", "1m", 2));

        Assert.Equal(200, await Send(limits, "POST", "/connect/token"));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token"));

        var http = Request("POST", "/connect/token", Browser);
        await new IpRateLimitMiddleware(_ => Task.CompletedTask, limits).InvokeAsync(http);

        Assert.Equal(429, http.Response.StatusCode);
        Assert.Equal("60", http.Response.Headers.RetryAfter.ToString());
        http.Response.Body.Position = 0;
        using var body = await JsonDocument.ParseAsync(http.Response.Body, cancellationToken: TestContext.Current.CancellationToken);
        var error = body.RootElement.GetProperty("errors")[0];
        Assert.Equal("too-many-requests", error.GetProperty("code").GetString());
        Assert.Equal("Slow down! Too many requests. Try again in 1m.", error.GetProperty("detail").GetString());
    }

    // A service answering in a format of its own writes its own body; the status and Retry-After are the platform's.
    [Fact]
    public async Task AServicesOwnRefusal_WritesTheBody()
    {
        var limits = Limits(new IpRateLimitOptions { GeneralRules = [Rule("post:*", "1s", 1)] }, refusal: new TextRefusal());

        Assert.Equal(200, await Send(limits, "POST", "/a"));
        var http = Request("POST", "/a", Browser);
        await new IpRateLimitMiddleware(_ => Task.CompletedTask, limits).InvokeAsync(http);

        Assert.Equal(429, http.Response.StatusCode);
        Assert.Equal("1", http.Response.Headers.RetryAfter.ToString());
        http.Response.Body.Position = 0;
        using var reader = new StreamReader(http.Response.Body);
        Assert.Equal("Slow down! Too many requests. Try again in 1s.", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task EachAddress_HasItsOwnAllowance()
    {
        var limits = Limits(Rule("post:*", "1m", 1));

        Assert.Equal(200, await Send(limits, "POST", "/a", Browser));
        Assert.Equal(429, await Send(limits, "POST", "/a", Browser));
        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("198.51.100.4")));
    }

    [Fact]
    public async Task ARequestMatchingNoRule_IsNotCounted()
    {
        var limits = Limits(Rule("post:/connect/token", "1m", 1));

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.Equal(200, await Send(limits, "GET", "/connect/token"));
            Assert.Equal(200, await Send(limits, "POST", "/accounts/prelogin"));
        }
    }

    // EnableEndpointRateLimiting (the default): a general rule counts each method and path apart, as
    // AspNetCoreRateLimit 5.0's counter key adds the request's verb and path.
    [Fact]
    public async Task AGeneralRule_CountsEachEndpointApart()
    {
        var limits = Limits(Rule("*", "1m", 2), Rule("post:*", "1s", 2));

        Assert.Equal(200, await Send(limits, "GET", "/a"));
        Assert.Equal(200, await Send(limits, "GET", "/b"));
        Assert.Equal(200, await Send(limits, "POST", "/a"));
        Assert.Equal(200, await Send(limits, "GET", "/c"));
        Assert.Equal(200, await Send(limits, "GET", "/A/"));
        Assert.Equal(429, await Send(limits, "GET", "/a"));
        Assert.Equal(200, await Send(limits, "POST", "/b"));
        Assert.Equal(200, await Send(limits, "POST", "/b"));
        Assert.Equal(429, await Send(limits, "POST", "/b"));
    }

    [Fact]
    public async Task APathRuleForEveryMethod_CountsEachMethodApart()
    {
        var limits = Limits(Rule("*:/x/*", "1m", 1));

        Assert.Equal(200, await Send(limits, "GET", "/x/1"));
        Assert.Equal(200, await Send(limits, "POST", "/x/1"));
        Assert.Equal(200, await Send(limits, "GET", "/x/2"));
        Assert.Equal(429, await Send(limits, "GET", "/x/1"));
        Assert.Equal(200, await Send(limits, "GET", "/y/1"));
    }

    [Fact]
    public async Task WithoutEndpointRateLimiting_OnlyRulesForEveryRequestApply_AcrossPaths()
    {
        var limits = Limits(new IpRateLimitOptions
        {
            EnableEndpointRateLimiting = false,
            GeneralRules = [Rule("post:*", "1m", 1), Rule("*", "1m", 3)],
        });

        Assert.Equal(200, await Send(limits, "POST", "/a"));
        Assert.Equal(200, await Send(limits, "POST", "/b"));
        Assert.Equal(200, await Send(limits, "GET", "/c"));
        Assert.Equal(429, await Send(limits, "POST", "/d"));
    }

    // Of the rules a request matches, the most restrictive for each period counts it, and the others don't: a
    // password sign-in with a rule of 10 a minute counts against those 10, not also a general 60.
    [Fact]
    public async Task ForEachPeriod_TheMostRestrictiveMatchingRuleCounts()
    {
        var limits = Limits(Rule("*", "1m", 5), Rule("post:/t", "1m", 2), Rule("*", "1m", 3));

        Assert.Equal(200, await Send(limits, "POST", "/t"));
        Assert.Equal(200, await Send(limits, "POST", "/t"));
        Assert.Equal(429, await Send(limits, "POST", "/t"));
        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(200, await Send(limits, "GET", "/x"));
        }

        Assert.Equal(429, await Send(limits, "GET", "/x"));
    }

    // Shortest period first, and counting stops at the first rule over its limit: a refused request doesn't spend the
    // longer periods' allowances.
    [Fact]
    public async Task CountingStops_AtTheFirstRuleOver_ShortestPeriodFirst()
    {
        var time = new FakeTimeProvider();
        var counters = new RecordingCounters(time);
        var limits = Limits(new IpRateLimitOptions { GeneralRules = [Rule("*", "1m", 3), Rule("*", "1s", 1)] }, counters: counters);

        Assert.Equal(200, await Send(limits, "GET", "/a"));
        Assert.Equal(["1s", "1m"], counters.Periods);

        counters.Periods.Clear();
        var http = Request("GET", "/a", Browser);
        await new IpRateLimitMiddleware(_ => Task.CompletedTask, limits).InvokeAsync(http);
        Assert.Equal(429, http.Response.StatusCode);
        Assert.Equal("1", http.Response.Headers.RetryAfter.ToString());
        Assert.Equal(["1s"], counters.Periods);

        // The second's window over, the minute's has counted one request, not two: two more fit, then the minute's refuses.
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(200, await Send(limits, "GET", "/a"));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(200, await Send(limits, "GET", "/a"));
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(429, await Send(limits, "GET", "/a"));
        Assert.Equal(["1s", "1s", "1m", "1s", "1m", "1s", "1m"], counters.Periods);
    }

    [Fact]
    public async Task ALimitOfZero_RefusesEveryRequest()
    {
        var limits = Limits(Rule("get:/z", "1m", 0));

        Assert.Equal(429, await Send(limits, "GET", "/z"));
        Assert.Equal(200, await Send(limits, "GET", "/y"));
    }

    // A token endpoint may also exchange a session: a rule for grants is left out for another grant before the most
    // restrictive is chosen, and keeps its own count, so exchanges spend the general rule's allowance, never sign-ins'.
    [Fact]
    public async Task ARuleForGrants_IsLeftOutBeforeTheChoice_AndKeepsItsOwnCount()
    {
        var signIns = Rule("post:/connect/token", "1m", 2);
        signIns.Grants = ["password"];
        var limits = Limits(Rule("post:*", "1m", 3), signIns);
        const string exchange = "grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange";

        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: exchange));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: exchange));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: "grant_type=password"));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: "grant_type=password"));
        Assert.Equal(429, await Send(limits, "POST", "/connect/token", form: "grant_type=password"));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: exchange));
        Assert.Equal(429, await Send(limits, "POST", "/connect/token", form: exchange));
    }

    [Fact]
    public async Task ARuleForGrants_CountsOnlyThoseGrants_AndLeavesTheFormReadable()
    {
        var rule = Rule("post:/connect/token", "1m", 1);
        rule.Grants = ["password"];
        var limits = Limits(rule);

        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: "grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange"));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: "grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange"));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: "grant_type=password&username=a"));

        var http = Request("POST", "/connect/token", Browser, "grant_type=password&username=a");
        string? read = null;
        await new IpRateLimitMiddleware(async next => read = (await next.Request.ReadFormAsync())["username"], limits).InvokeAsync(http);
        Assert.Equal(429, http.Response.StatusCode);
        Assert.Null(read);

        var allowed = Request("POST", "/connect/token", IPAddress.Parse("198.51.100.5"), "grant_type=password&username=b");
        await new IpRateLimitMiddleware(async next => read = (await next.Request.ReadFormAsync())["username"], limits).InvokeAsync(allowed);
        Assert.Equal("b", read);
    }

    // Reading the form buffers the body, so the limiter reads it only for a rule that names grants.
    [Fact]
    public async Task ARuleWithoutGrants_LeavesTheFormUnread()
    {
        var limits = Limits(Rule("post:/connect/token", "1m", 5));
        var http = Request("POST", "/connect/token", Browser, "grant_type=password&username=a");
        var body = new FailingBody(new IOException("The limiter read the body."));
        http.Request.Body = body;

        await new IpRateLimitMiddleware(_ => Task.CompletedTask, limits).InvokeAsync(http);

        Assert.Equal(200, http.Response.StatusCode);
        Assert.Same(body, http.Request.Body);
    }

    // Joined, a repeated grant_type reads as "password,password", which no rule lists, while the
    // endpoint binds the first value and serves a password sign-in. A form naming no single grant counts.
    [Theory]
    [ClassData(typeof(FormsNamingNoSingleGrant))]
    public async Task ARuleForGrants_CountsAFormNamingNoSingleGrant(string form)
    {
        var rule = Rule("post:/connect/token", "1m", 2);
        rule.Grants = ["password"];
        var limits = Limits(rule);

        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: form));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: "grant_type=password&username=a"));
        Assert.Equal(429, await Send(limits, "POST", "/connect/token", form: form));
    }

    [Fact]
    public async Task ARuleForGrants_CountsARequestWithoutAForm()
    {
        var rule = Rule("post:/connect/token", "1m", 1);
        rule.Grants = ["password"];
        var limits = Limits(rule);

        Assert.Equal(200, await Send(limits, "POST", "/connect/token"));
        Assert.Equal(429, await Send(limits, "POST", "/connect/token", form: "grant_type=password"));
    }

    // A form the server will not read (more keys than its form options allow) names no grant and counts; the endpoint
    // answers it, rather than the limiter failing the request.
    [Fact]
    public async Task ARuleForGrants_CountsAFormTooLargeToRead_AndTheEndpointAnswers()
    {
        var rule = Rule("post:/connect/token", "1m", 1);
        rule.Grants = ["password"];
        var limits = Limits(rule);
        var form = "grant_type=password&" + string.Join('&', Enumerable.Range(0, 1100).Select(key => $"k{key}=v"));

        var http = Request("POST", "/connect/token", Browser, form);
        var answered = false;
        await new IpRateLimitMiddleware(_ => { answered = true; return Task.CompletedTask; }, limits).InvokeAsync(http);

        Assert.True(answered);
        Assert.Equal(200, http.Response.StatusCode);
        Assert.Equal(429, await Send(limits, "POST", "/connect/token", form: "grant_type=password"));
    }

    // A body cut short, or one the server refuses (BadHttpRequestException is an IOException), names no grant and
    // counts; the endpoint answers it, rather than the limiter failing the request.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARuleForGrants_CountsABodyThatCannotBeRead_AndTheEndpointAnswers(bool refused)
    {
        var rule = Rule("post:/connect/token", "1m", 1);
        rule.Grants = ["password"];
        var limits = Limits(rule);

        var http = Request("POST", "/connect/token", Browser, "grant_type=password");
        http.Request.Body = new FailingBody(refused
            ? new BadHttpRequestException("Request body too large.", StatusCodes.Status413PayloadTooLarge)
            : new IOException("The client disconnected."));
        var answered = false;
        await new IpRateLimitMiddleware(_ => { answered = true; return Task.CompletedTask; }, limits).InvokeAsync(http);

        Assert.True(answered);
        Assert.Equal(200, http.Response.StatusCode);
        Assert.Equal(429, await Send(limits, "POST", "/connect/token", form: "grant_type=password"));
    }

    // The endpoint reads the body the limiter read, from its start, however it reads it: a form the limiter read
    // whole, and one it gave up on partway (more keys than the form options allow).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARuleForGrants_LeavesTheBodyAtItsStart(bool tooLargeToRead)
    {
        var rule = Rule("post:/connect/token", "1m", 5);
        rule.Grants = ["password"];
        var limits = Limits(rule);
        var form = "grant_type=password&username=a"
            + (tooLargeToRead ? "&" + string.Join('&', Enumerable.Range(0, 1100).Select(key => $"k{key}=v")) : string.Empty);

        var http = Request("POST", "/connect/token", Browser, form);
        string? read = null;
        await new IpRateLimitMiddleware(
            async next =>
            {
                using var reader = new StreamReader(next.Request.Body, leaveOpen: true);
                read = await reader.ReadToEndAsync(TestContext.Current.CancellationToken);
            },
            limits).InvokeAsync(http);

        Assert.Equal(form, read);
    }

    // An IPv4 client reached over an IPv6 socket is the same client, with the same allowance and the same whitelist.
    [Fact]
    public async Task AnIPv4AddressCarriedInIPv6_IsTheIPv4Address()
    {
        var limits = Limits(new IpRateLimitOptions { IpWhitelist = ["172.18.0.0/16"], GeneralRules = [Rule("post:*", "1m", 1)] });

        Assert.Equal(200, await Send(limits, "POST", "/a", Browser));
        Assert.Equal(429, await Send(limits, "POST", "/a", Browser.MapToIPv6()));
        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("::ffff:172.18.3.4")));
        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("::ffff:172.18.3.4")));
    }

    // Routing serves /connect/token/ as /connect/token, so the limiter counts it the same.
    [Theory]
    [InlineData("/connect/token/")]
    [InlineData("/connect/token//")]
    [InlineData("//connect//token")]
    [InlineData("/Connect/Token/")]
    public async Task ARoutingEquivalentSpelling_CountsAgainstTheSameRule(string spelling)
    {
        var rule = Rule("post:/connect/token", "1m", 2);
        rule.Grants = ["password"];
        var limits = Limits(rule);

        Assert.Equal(200, await Send(limits, "POST", spelling, form: "grant_type=password"));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token", form: "grant_type=password"));
        Assert.Equal(429, await Send(limits, "POST", spelling, form: "grant_type=password"));
    }

    [Theory]
    [InlineData(null, "/")]
    [InlineData("/", "/")]
    [InlineData("//", "/")]
    [InlineData("/Accounts/Password-Hint/", "/accounts/password-hint")]
    [InlineData("/a//b///c/", "/a/b/c")]
    public void Paths_AreNormalized(string? path, string expected)
    {
        Assert.Equal(expected, IpRateLimiting.Normalized(path));
    }

    [Fact]
    public async Task AWhitelistedNetwork_IsNeverLimited()
    {
        var limits = Limits(new IpRateLimitOptions { IpWhitelist = ["172.18.0.0/16", "10.0.0.7"], GeneralRules = [Rule("*", "1m", 1)] });

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("172.18.3.4")));
            Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("10.0.0.7")));
        }
    }

    // A single IPv6 address is that address alone, not its /64.
    [Fact]
    public async Task AWhitelistedIPv6Address_IsThatAddressAlone()
    {
        var limits = Limits(new IpRateLimitOptions { IpWhitelist = ["2001:db8::7"], GeneralRules = [Rule("*", "1m", 1)] });

        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("2001:db8::7")));
        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("2001:db8::7")));
        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse("2001:db8::8")));
        Assert.Equal(429, await Send(limits, "POST", "/a", IPAddress.Parse("2001:db8::8")));
    }

    // EndpointWhitelist's *:path form whitelists the path for every method. The entry is matched against *:path as
    // well as verb:path, as rules are, so an entry whose method is a one-character wildcard whitelists every method too.
    [Theory]
    [InlineData("*:/api/v1/widgets")]
    [InlineData("?:/api/v1/widgets")]
    public async Task AWhitelistedEndpointForEveryMethod_IsNeverLimited(string whitelisted)
    {
        var limits = Limits(new IpRateLimitOptions
        {
            EndpointWhitelist = [whitelisted],
            GeneralRules = [Rule("*", "1m", 1)],
        });

        foreach (var method in new[] { "GET", "POST", "GET", "POST" })
        {
            Assert.Equal(200, await Send(limits, method, "/api/v1/widgets"));
        }

        Assert.Equal(200, await Send(limits, "GET", "/api/v1/gadgets"));
        Assert.Equal(429, await Send(limits, "GET", "/api/v1/gadgets"));
    }

    // EndpointWhitelist: a route counted some other way is never limited here, and counts against no rule.
    [Fact]
    public async Task AWhitelistedEndpoint_IsNeverLimited_AndCountsAgainstNoRule()
    {
        var limits = Limits(new IpRateLimitOptions
        {
            EndpointWhitelist = ["post:/identity/accounts/register/*"],
            GeneralRules = [Rule("post:*", "1m", 1)],
        });

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(200, await Send(limits, "POST", "/identity/accounts/register/finish"));
            Assert.Equal(200, await Send(limits, "POST", "/Identity/Accounts/Register/Finish/"));
        }

        Assert.Equal(200, await Send(limits, "POST", "/a"));
        Assert.Equal(429, await Send(limits, "POST", "/a"));
        var gets = Limits(new IpRateLimitOptions
        {
            EndpointWhitelist = ["post:/identity/accounts/register/*"],
            GeneralRules = [Rule("*", "1m", 1)],
        });
        Assert.Equal(200, await Send(gets, "GET", "/identity/accounts/register/finish"));
        Assert.Equal(429, await Send(gets, "GET", "/identity/accounts/register/finish"));
    }

    [Fact]
    public async Task SelfHosted_OrDisabled_NothingIsLimited()
    {
        var selfHosted = Limits(new IpRateLimitOptions { GeneralRules = [Rule("*", "1m", 1)] }, selfHosted: true);
        var disabled = Limits(new IpRateLimitOptions { Enabled = false, GeneralRules = [Rule("*", "1m", 1)] });

        for (var attempt = 0; attempt < 3; attempt++)
        {
            Assert.Equal(200, await Send(selfHosted, "POST", "/a"));
            Assert.Equal(200, await Send(disabled, "POST", "/a"));
        }
    }

    [Theory]
    [InlineData("1s", 1)]
    [InlineData("1m", 60)]
    [InlineData("60m", 3600)]
    [InlineData("1h", 3600)]
    [InlineData("1d", 86400)]
    // The longest period, in each unit.
    [InlineData("31536000s", 31536000)]
    [InlineData("525600m", 31536000)]
    [InlineData("8760h", 31536000)]
    [InlineData("365d", 31536000)]
    public void Periods_ReadInSeconds(string text, int seconds)
    {
        Assert.Equal(TimeSpan.FromSeconds(seconds), IpRateLimiting.Period(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("m")]
    [InlineData("0m")]
    [InlineData("-1m")]
    [InlineData("1w")]
    [InlineData("1.5m")]
    [InlineData("+5m")]
    [InlineData("5 m")]
    [InlineData("1,000m")]
    [InlineData("01m")]
    [InlineData(" 1m")]
    [InlineData("1m ")]
    // AspNetCoreRateLimit, whose settings these are, refuses an upper-case unit.
    [InlineData("1S")]
    [InlineData("1M")]
    [InlineData("1H")]
    [InlineData("1D")]
    // Longer than 365 days, in each unit, and too long for a TimeSpan.
    [InlineData("31536001s")]
    [InlineData("525601m")]
    [InlineData("8761h")]
    [InlineData("366d")]
    [InlineData("2147483647d")]
    public void Periods_NotANumberAndAUnit_Throw(string text)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => IpRateLimiting.Period(text));

        Assert.Equal(
            $"'{text}' is not a rate limit period. Write a whole number without a leading zero or spaces, then s (seconds), m (minutes), h (hours) or d (days) in lower case, for example 1m, for a period of at most 365 days.",
            exception.Message);
    }

    // Strict: IPAddress.TryParse's legacy IPv4 forms ("10" as 0.0.0.10, "010.0.0.0" as 8.0.0.0) would whitelist an
    // address the operator didn't write, and a prefix length takes no sign, spaces or leading zero. An IPv6 entry takes no
    // brackets, port or zone, an IPv4 address mapped into IPv6 never matches (a client's is counted as IPv4), and a
    // network with bits set past its prefix would whitelist more than the address written.
    [Theory]
    [InlineData("not-an-address")]
    [InlineData("10")]
    [InlineData("010.0.0.0")]
    [InlineData("10.1")]
    [InlineData("0x0a.0.0.1")]
    [InlineData(" 10.0.0.1")]
    [InlineData("10.0.0.1 ")]
    [InlineData("010.0.0.0/8")]
    [InlineData("10.0.0.0/08")]
    [InlineData("10.0.0.0/+8")]
    [InlineData("10.0.0.0/ 8")]
    [InlineData("10.0.0.0/")]
    [InlineData("10.0.0.1/8")]
    [InlineData("2001:db8::1/32")]
    [InlineData("[2001:db8::1]")]
    [InlineData("[2001:db8::1]:443")]
    [InlineData("[2001:db8::]/32")]
    [InlineData("2001:db8::1%5")]
    [InlineData("2001:db8::1%eth0")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("::ffff:10.0.0.0/104")]
    public void AWhitelistEntry_NeitherAddressNorNetwork_Throws(string entry)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => Limits(new IpRateLimitOptions { IpWhitelist = [entry], GeneralRules = [Rule("*", "1m", 1)] }));

        Assert.Equal(
            $"'{entry}' in IpRateLimitOptions:IpWhitelist is neither an IP address nor a network in CIDR (Classless Inter-Domain Routing) notation. "
            + "Write an IPv4 address as four decimal numbers (10.0.0.1), never mapped into IPv6; an IPv6 address without brackets, port or "
            + "zone (2001:db8::1); or a network as its first address, a slash and a prefix length (10.0.0.0/8).",
            exception.Message);
    }

    [Theory]
    [InlineData("10.0.0.0/8", "10.200.3.4")]
    [InlineData("0.0.0.0/0", "192.0.2.1")]
    [InlineData("2001:db8::/32", "2001:db8:1::5")]
    [InlineData("2001:db8::1", "2001:db8::1")]
    public async Task AStrictWhitelistEntry_IsRead(string entry, string address)
    {
        var limits = Limits(new IpRateLimitOptions { IpWhitelist = [entry], GeneralRules = [Rule("*", "1m", 1)] });

        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse(address)));
        Assert.Equal(200, await Send(limits, "POST", "/a", IPAddress.Parse(address)));
    }

    // Existing settings spell a rule's endpoint in any case, and with stray spaces.
    [Fact]
    public async Task ARulesEndpoint_IsMatchedWithoutCase()
    {
        var limits = Limits(Rule(" POST:/Connect/Token ", "1m", 1));

        Assert.Equal(200, await Send(limits, "POST", "/connect/token"));
        Assert.Equal(429, await Send(limits, "POST", "/connect/token"));
    }

    // Existing settings spell a whitelisted endpoint in any case, and with stray spaces.
    [Fact]
    public async Task AWhitelistedEndpoint_IsMatchedWithoutCase()
    {
        var limits = Limits(new IpRateLimitOptions
        {
            EndpointWhitelist = [" POST:/Connect/Token "],
            GeneralRules = [Rule("*", "1m", 1)],
        });

        Assert.Equal(200, await Send(limits, "POST", "/connect/token"));
        Assert.Equal(200, await Send(limits, "POST", "/connect/token"));
    }

    // A '*' in the path where the rule has its own '*' is still matched by the wildcard, so the request counts.
    [Fact]
    public async Task AWildcardRule_CountsAPathWithALiteralStar()
    {
        var limits = Limits(Rule("get:/files/*b", "1m", 1));

        Assert.Equal(200, await Send(limits, "GET", "/files/*ab"));
        Assert.Equal(429, await Send(limits, "GET", "/files/*ab"));
    }

    // A request with no client address (one not over a socket) has nothing to count it by, and goes on.
    [Fact]
    public async Task ARequestWithoutAnAddress_IsNotCounted()
    {
        var limits = Limits(Rule("*", "1m", 0));
        var http = new DefaultHttpContext();
        http.Request.Method = "GET";
        http.Request.Path = "/a";

        Assert.Null(await limits.CountAsync(http));
    }

    [Theory]
    [InlineData("/api/v1/*/actions/archive", "/api/v1/widgets/kitchen/actions/archive", true)]
    [InlineData("/api/v1/*/actions/archive", "/api/v1/widgets/kitchen/actions/archive/x", false)]
    [InlineData("/accounts/prelogin*", "/accounts/prelogin/password", true)]
    [InlineData("/connect/token", "/connect/tokens", false)]
    [InlineData("post:*", "post:/a/b", true)]
    [InlineData("post:*", "*:/a", false)]
    [InlineData("*:/accounts/*", "get:/accounts/x", true)]
    [InlineData("get:/a?c", "get:/abc", true)]
    [InlineData("get:/a?c", "get:/ac", false)]
    [InlineData("*a*b", "xxaxxb", true)]
    [InlineData("*a*b", "xxbxxa", false)]
    [InlineData("/a/*b", "/a/*xb", true)]
    [InlineData("/a/*", "/a/*", true)]
    public void Patterns_MatchWhole(string pattern, string path, bool expected)
    {
        Assert.Equal(expected, IpRateLimiting.Matches(pattern, path));
    }

    internal static IpRateLimitRule Rule(string endpoint, string period, int limit) =>
        new() { Endpoint = endpoint, Period = period, Limit = limit };

    private static IpRateLimiting Limits(params IpRateLimitRule[] rules) =>
        Limits(new IpRateLimitOptions { GeneralRules = [.. rules] });

    internal static IpRateLimiting Limits(IpRateLimitOptions options, bool selfHosted = false, IIpRateLimitRefusal? refusal = null, IRateLimitCounters? counters = null) =>
        new(
            Options.Create(options),
            new Install(selfHosted),
            refusal ?? new PlatformIpRateLimitRefusal(),
            counters ?? new MemoryRateLimitCounters(new FakeTimeProvider()),
            NullLogger<IpRateLimiting>.Instance);

    /// <summary>
    /// Forms that name no single <c>grant_type</c>.
    /// </summary>
    public sealed class FormsNamingNoSingleGrant : TheoryData<string>
    {
        public FormsNamingNoSingleGrant()
        {
            Add(new TheoryDataRow<string>(
                """
                grant_type=password&grant_type=password&username=a
                """)
            { TestDisplayName = "The same grant twice" });
            Add(new TheoryDataRow<string>(
                """
                grant_type=password&grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange
                """)
            { TestDisplayName = "A password grant, then a token exchange" });
            Add(new TheoryDataRow<string>(
                """
                grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Atoken-exchange&grant_type=password
                """)
            { TestDisplayName = "A token exchange, then a password grant" });
            Add(new TheoryDataRow<string>("username=a") { TestDisplayName = "No grant_type" });
        }
    }

    /// <summary>
    /// An install, self-hosted or in Bitwarden's cloud.
    /// </summary>
    private sealed class Install(bool selfHosted) : IBitwardenEnvironment
    {
        public string Version => "1.0.0";

        public string? GitHash => null;

        public bool SelfHosted => selfHosted;

        public string? SelfHostFlavor => selfHosted ? "test" : null;
    }

    /// <summary>
    /// Counts in memory, and records each count's period.
    /// </summary>
    private sealed class RecordingCounters(TimeProvider time) : IRateLimitCounters
    {
        private readonly MemoryRateLimitCounters _inner = new(time);

        public List<string> Periods { get; } = [];

        public ValueTask<bool> TryTakeAsync(string bucket, int limit, TimeSpan period, CancellationToken cancellationToken = default)
        {
            Periods.Add(period == TimeSpan.FromSeconds(1) ? "1s" : "1m");
            return _inner.TryTakeAsync(bucket, limit, period, cancellationToken);
        }
    }

    /// <summary>
    /// A service's own refusal body: the sentence alone, as text.
    /// </summary>
    private sealed class TextRefusal : IIpRateLimitRefusal
    {
        public Task WriteAsync(HttpContext http, string message) => http.Response.WriteAsync(message);
    }

    /// <summary>
    /// A request body whose every read fails.
    /// </summary>
    private sealed class FailingBody(Exception failure) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw failure;

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromException<int>(failure);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            Task.FromException<int>(failure);

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    internal static async Task<int> Send(IpRateLimiting limits, string method, string path, IPAddress? from = null, string? form = null)
    {
        var http = Request(method, path, from ?? Browser, form);
        await new IpRateLimitMiddleware(_ => Task.CompletedTask, limits).InvokeAsync(http);

        return http.Response.StatusCode;
    }

    private static DefaultHttpContext Request(string method, string path, IPAddress from, string? form = null)
    {
        var http = new DefaultHttpContext();
        http.Request.Method = method;
        http.Request.Path = path;
        http.Connection.RemoteIpAddress = from;
        http.Response.Body = new MemoryStream();

        if (form is not null)
        {
            http.Request.ContentType = "application/x-www-form-urlencoded";
            http.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(form));
        }

        return http;
    }
}

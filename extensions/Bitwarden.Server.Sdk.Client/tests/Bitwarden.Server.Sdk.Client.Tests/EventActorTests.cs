using Bitwarden.Server.Sdk.Context;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Bitwarden.Server.Sdk.Client.Tests.ContextHandlerHarness;

namespace Bitwarden.Server.Sdk.Client.Tests;

/// <summary>
/// A call made while handling an event, held to the rule that the event's actor is for the record only.
/// </summary>
public sealed class EventActorTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static readonly Guid Publisher = Guid.NewGuid();

    private const string Refusal =
        "A call made while handling an event is inside an OutgoingCall statement that names no person and is "
        + "not the system's (AboutOrganization, AboutOrganizationWithoutProvider or WithoutProvider), so it speaks "
        + "for whoever is acting, and while an event is handled nobody is. "
        + "A consumer acts with its own authority, and the event's actor is for the record only. "
        + "Make the call the service's own with no statement, or with OutgoingCall.AsSystem(organization), AsSystem(), AsSystemAbout(user) "
        + "or AsSystemForProvider(provider); name a person with OutgoingCall.AboutUser only where the callee declares "
        + "[AcceptsAssertedContext] for this service. OutgoingCall:RefuseEventActor is on.";

    // A consumer of an event a person's request published: the event's context records them, never acting, so a call
    // with no statement is the service's own and carries them for the record only.
    [Fact]
    public async Task Send_HandlingAnEventNamingAPerson_NoStatement_SentAsTheServicesOwn()
    {
        HttpRequestMessage sent;

        using (ContextScope.BeginForEvent(new StatedContext { UserId = Publisher, OrganizationId = Guid.NewGuid() }))
        {
            sent = await SendHandlingAnEvent(ContextScope.Current!, refuse: true);
        }

        Assert.False(sent.Headers.Contains(BitwardenHeaders.User));
        Assert.Equal(CallerCredential.System, Carried(sent).Credential);
        Assert.Equal(Publisher, Carried(sent).RecordedUser);
    }

    // AboutOrganization replaces the organization only, so the event's person would go along.
    // Held wrong even when the event names nobody, so a test publishing an empty context catches it.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Send_HandlingAnEvent_AboutOrganization_Refused(bool eventNamesAPerson)
    {
        var context = new StatedContext { UserId = eventNamesAPerson ? Publisher : null };

        using (ContextScope.BeginForEvent(context))
        using (OutgoingCall.AboutOrganization(Guid.NewGuid()))
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => SendHandlingAnEvent(context, refuse: true));

            Assert.Equal(Refusal, refusal.Message);
        }
    }

    // The service's own call, or one naming its person outright, is what a consumer makes.
    [Fact]
    public async Task Send_HandlingAnEventNamingAPerson_AsSystemOrNamingThePerson_Sent()
    {
        var context = new StatedContext { UserId = Publisher };
        var organization = Guid.NewGuid();
        var named = Guid.NewGuid();
        HttpRequestMessage system;
        HttpRequestMessage about;

        using (ContextScope.BeginForEvent(context))
        {
            using (OutgoingCall.AsSystem(organization, recordedAs: Publisher))
            {
                system = await SendHandlingAnEvent(context, refuse: true);
            }

            using (OutgoingCall.AboutUser(named))
            {
                about = await SendHandlingAnEvent(context, refuse: true);
            }
        }

        Assert.False(system.Headers.Contains(BitwardenHeaders.User));
        Assert.Equal(Publisher, Carried(system).RecordedUser);
        Assert.Equal(named.ToString(), about.Headers.GetValues(BitwardenHeaders.User).Single());
    }

    // An event naming nobody carries nobody: a plain call is the service's own already.
    [Fact]
    public async Task Send_HandlingAnEventNamingNobody_NoStatement_Sent()
    {
        var context = new StatedContext { OrganizationId = Guid.NewGuid() };
        HttpRequestMessage sent;

        using (ContextScope.BeginForEvent(context))
        {
            sent = await SendHandlingAnEvent(context, refuse: true);
        }

        Assert.False(sent.Headers.Contains(BitwardenHeaders.User));
    }

    // A job's own scope, or one a handler begins inside the event's to name somebody on purpose, is not the event's.
    [Fact]
    public async Task Send_InAScopeNotAnEvents_NoStatement_Sent()
    {
        var context = new StatedContext { UserId = Guid.NewGuid() };
        HttpRequestMessage sent;

        using (ContextScope.BeginForEvent(new StatedContext { UserId = Publisher }))
        using (ContextScope.Begin(context))
        {
            sent = await SendHandlingAnEvent(context, refuse: true);
        }

        Assert.Equal(context.UserId.ToString(), sent.Headers.GetValues(BitwardenHeaders.User).Single());
    }

    // The options bind from OutgoingCall:RefuseEventActor, off unless set.
    [Theory]
    [InlineData(null, false)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public void AddBitwardenClient_BindsRefuseEventActor(string? setting, bool expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["OutgoingCall:RefuseEventActor"] = setting })
            .Build();
        var services = new ServiceCollection()
            .AddSingleton<IConfiguration>(configuration);
        services.AddBitwardenClient<IDisposable, Recorder>("some-service", ["some.scope"]);
        services.AddBitwardenClient<IAsyncDisposable, AsyncRecorder>("other-service", ["other.scope"]);

        var options = services.BuildServiceProvider()
            .GetRequiredService<Microsoft.Extensions.Options.IOptions<OutgoingCallOptions>>().Value;

        Assert.Equal(expected, options.RefuseEventActor);
    }
}

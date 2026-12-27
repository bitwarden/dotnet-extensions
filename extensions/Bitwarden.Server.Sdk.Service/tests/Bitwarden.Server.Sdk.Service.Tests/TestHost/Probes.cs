using System.Security.Claims;
using Bitwarden.Server.Sdk.Authorization;
using Bitwarden.Server.Sdk.Context;
using Bitwarden.Server.Sdk.Resources;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using static Bitwarden.Server.Sdk.Resources.StandardResponses;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public static class Probes
{
    public const string ReentryReason = "The probe stands for an operation whose loop-back is declared.";

    public const string FlaggedProbeFlag = "probe-flag";

    public static readonly Guid CreatedOrganization = new("c0000000-0000-4000-8000-0000000000c1");

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        var probes = endpoints.MapGroup("api/v1/probes").WithStandards();
        probes.MapGet("role", GetRoleProbe);
        probes.MapGet("provider-role", GetProviderRoleProbe);
        probes.MapGet("owners", GetOwnersProbe);
        probes.MapGet("sparse", GetSparseProbe);
        probes.MapGet("", ListProbes);
        probes.MapGet("large-pages", ListLargePageProbes);
        probes.MapGet("current", GetProbe);
        probes.MapGet("system-about-person", GetSystemProbe);
        probes.MapGet("another-system-about-person", GetAnotherSystemProbe);
        probes.MapGet("flagged", GetFlaggedProbe);
        probes.MapGet("downstream", GetDownstreamProbe);
        probes.MapGet("reentry-accepted", GetReentryAcceptedProbe);
        probes.MapGet("credential", GetCredentialProbe);
        probes.MapGet("credential-owners", GetCredentialOwnersProbe);
        probes.MapGet("credential-person", GetCredentialPersonProbe);
        probes.MapGet("credential-downstream", GetCredentialDownstreamProbe);
        probes.MapPost("current/actions/named", NameOrganization);
        probes.MapPost("current/actions/named-provider", NameProvider);
        probes.MapGet("creates", GetCreatesProbe);
        probes.MapGet("creates-two", GetCreatesTwoProbe);
        probes.MapGet("creates-undeclared", GetCreatesUndeclaredProbe);
        probes.MapGet("send", GetSendProbe);
        probes.MapGet("any-scope", GetAnyScopeProbe);
        probes.MapPost("", CreateProbe);
        probes.MapPost("current/actions/mark", Mark);

        endpoints.MapGroup("api/v1/organizations").WithStandards().MapGet("{organizationId}/probe", GetNamedProbe);
    }

    [StandardReadOne("role")]
    public static ResourceDocument<Probe> GetRoleProbe(IContext context, ICallerRole caller) =>
        ReadOneResponse(new Probe
        {
            Id = "role",
            ActingUser = context.UserId,
            Note = $"{caller.Role} {caller.Holds(OrganizationPermission.ManageUsers)}",
        });

    [StandardReadOne("provider-role")]
    [Authorization(Provider = ContextRequirement.Optional)]
    public static ResourceDocument<Probe> GetProviderRoleProbe(IContext context, ICallerRole caller) =>
        ReadOneResponse(new Probe
        {
            Id = "provider-role",
            ActingUser = context.UserId,
            Note = caller.ProviderRole.ToString(),
        });

    [StandardReadOne("owners")]
    [Authorization(OrganizationRole = OrganizationRole.Owner)]
    public static ResourceDocument<Probe> GetOwnersProbe(IContext context) =>
        ReadOneResponse(new Probe { Id = "owners", ActingUser = context.UserId });

    [StandardReadOne("sparse")]
    public static ResourceDocument<Probe> GetSparseProbe(IContext context, Fields<Probe> fields = default) =>
        ReadOneResponse(Sparse(context, "sparse", fields), fields);

    [StandardReadMany]
    public static PagedResourceListDocument<Probe> ListProbes(
        IContext context,
        Fields<Probe> fields = default,
        PageNumber pageNumber = default,
        PageSize pageSize = default)
    {
        var page = new Page { Number = pageNumber, Size = pageSize };
        Probe[] all = [Sparse(context, "one", fields), Sparse(context, "two", fields)];

        return ReadManyResponse(all.ToPaged(page), page, fields);
    }

    [StandardReadMany("large-pages")]
    public static PagedResourceListDocument<Probe> ListLargePageProbes(
        PageNumber pageNumber = default,
        [MaximumPageSize(1000)] PageSize pageSize = default)
    {
        var page = new Page(pageNumber, pageSize);
        Probe[] all = [.. Enumerable.Range(1, 1200).Select(each => new Probe { Id = each.ToString(System.Globalization.CultureInfo.InvariantCulture) })];

        return ReadManyResponse(all.ToPaged(page), page);
    }

    private static Probe Sparse(IContext context, string id, Fields<Probe> fields) => new()
    {
        Id = id,
        ActingUser = context.UserId,
        Note = fields.Includes("note") ? "worked out" : null,
        Secret = "2.c|i|m",
        Costly = fields.Includes("costly") ? "worked out at a cost" : null,
    };

    [StandardReadOne("current")]
    public static ResourceDocument<Probe> GetProbe(IContext context) =>
        ReadOneResponse(new Probe { Id = "current", ActingUser = context.UserId });

    [StandardReadOne("system-about-person")]
    [AcceptsAssertedContext("The test service's own calls about a person.", "some-service")]
    public static ResourceDocument<Probe> GetSystemProbe(IContext context) =>
        ReadOneResponse(new Probe { Id = "system-about-person", ActingUser = context.UserId });

    [StandardReadOne("another-system-about-person")]
    [AcceptsAssertedContext("Another service's own calls about a person.", "another-service")]
    public static ResourceDocument<Probe> GetAnotherSystemProbe(IContext context) =>
        ReadOneResponse(new Probe { Id = "another-system-about-person", ActingUser = context.UserId });

    [StandardReadOne("flagged")]
    [Bitwarden.Server.Sdk.Features.RequireFeature(Probes.FlaggedProbeFlag)]
    public static ResourceDocument<Probe> GetFlaggedProbe(IContext context) =>
        ReadOneResponse(new Probe { Id = "flagged", ActingUser = context.UserId });

    [StandardReadOne("downstream")]
    public static async Task<ResourceDocument<Probe>> GetDownstreamProbe(
        IContext context,
        DownstreamClient downstream,
        CancellationToken cancellationToken)
    {
        await downstream.CallAsync(cancellationToken);

        return ReadOneResponse(new Probe { Id = "downstream", ActingUser = context.UserId });
    }

    [StandardReadOne("reentry-accepted")]
    [AcceptsReentry(ReentryReason)]
    public static async Task<ResourceDocument<Probe>> GetReentryAcceptedProbe(
        DownstreamClient downstream,
        CancellationToken cancellationToken)
    {
        await downstream.CallAsync(cancellationToken);

        return ReadOneResponse(new Probe { Id = "reentry-accepted" });
    }

    [StandardReadOne("credential")]
    [AcceptsOrganizationCredential(SessionHost.OrganizationCredentialScope)]
    public static ResourceDocument<Probe> GetCredentialProbe(IContext context, ICallerRole caller) =>
        ReadOneResponse(new Probe
        {
            Id = "credential",
            ActingUser = context.UserId,
            Note = $"{context.OrganizationId} {caller.Role} {caller.Holds(OrganizationPermission.ManageUsers)}",
        });

    [StandardReadOne("credential-owners")]
    [Authorization(OrganizationRole = OrganizationRole.Owner, Permission = OrganizationPermission.ManagePolicies)]
    [AcceptsOrganizationCredential(SessionHost.OrganizationCredentialScope)]
    public static ResourceDocument<Probe> GetCredentialOwnersProbe(IContext context) =>
        ReadOneResponse(new Probe { Id = "credential-owners", ActingUser = context.UserId });

    [StandardReadOne("credential-person")]
    [Authorization(User = ContextRequirement.Required, Organization = ContextRequirement.Required)]
    [AcceptsOrganizationCredential(SessionHost.OrganizationCredentialScope)]
    public static ResourceDocument<Probe> GetCredentialPersonProbe(IContext context) =>
        ReadOneResponse(new Probe { Id = "credential-person", ActingUser = context.UserId });

    [StandardReadOne("credential-downstream")]
    [AcceptsOrganizationCredential(SessionHost.OrganizationCredentialScope)]
    public static async Task<ResourceDocument<Probe>> GetCredentialDownstreamProbe(
        IContext context,
        DownstreamClient downstream,
        CancellationToken cancellationToken)
    {
        await downstream.CallAsync(cancellationToken);

        return ReadOneResponse(new Probe { Id = "credential-downstream", ActingUser = context.UserId });
    }

    [StandardReadOne("/api/v1/organizations/{organizationId}/probe")]
    [Authorization(Organization = ContextRequirement.Forbidden, User = ContextRequirement.Required)]
    [NamesOrganization]
    public static async Task<ResourceDocument<Probe>> GetNamedProbe(
        Guid organizationId,
        IContext context,
        ICallerRole caller,
        DownstreamClient downstream,
        CancellationToken cancellationToken)
    {
        // Two different reads: the same one twice would be answered once, from the request memo.
        await downstream.CallAsync(cancellationToken);
        await downstream.CallAsync("api/v1/things?page[number]=2", cancellationToken);

        return ReadOneResponse(new Probe
        {
            Id = organizationId.ToString(),
            ActingUser = context.UserId,
            Note = $"{context.OrganizationId} {caller.Role} {caller.Holds(OrganizationPermission.ManageUsers)}",
        });
    }

    [StandardAction("named", template: "current")]
    [Authorization(Organization = ContextRequirement.Forbidden, User = ContextRequirement.Required)]
    [NamesOrganization]
    public static async Task NameOrganization(NamedOrganization request, DownstreamClient downstream, CancellationToken cancellationToken)
    {
        await downstream.CallAsync(cancellationToken);
    }

    [StandardAction("named-provider", template: "current")]
    [Authorization(Organization = ContextRequirement.Forbidden, Provider = ContextRequirement.Forbidden, User = ContextRequirement.Required)]
    [NamesProvider]
    public static async Task NameProvider(NamedProvider request, DownstreamClient downstream, CancellationToken cancellationToken)
    {
        await downstream.CallAsync(cancellationToken);
    }

    [StandardReadOne("creates")]
    [Authorization(Organization = ContextRequirement.Forbidden, User = ContextRequirement.Required)]
    [CreatesOrganization]
    public static async Task<ResourceDocument<Probe>> GetCreatesProbe(
        IContext context,
        DownstreamClient downstream,
        CancellationToken cancellationToken)
    {
        using (Bitwarden.Server.Sdk.Client.OutgoingCall.AboutCreatedOrganization(Probes.CreatedOrganization))
        {
            await downstream.CallAsync(cancellationToken);
        }

        return ReadOneResponse(new Probe { Id = "creates", ActingUser = context.UserId });
    }

    [StandardReadOne("creates-two")]
    [Authorization(Organization = ContextRequirement.Forbidden, User = ContextRequirement.Required)]
    [CreatesOrganization]
    public static async Task<ResourceDocument<Probe>> GetCreatesTwoProbe(
        IContext context,
        DownstreamClient downstream,
        CancellationToken cancellationToken)
    {
        using (Bitwarden.Server.Sdk.Client.OutgoingCall.AboutCreatedOrganization(Probes.CreatedOrganization))
        {
            await downstream.CallAsync(cancellationToken);
        }

        using (Bitwarden.Server.Sdk.Client.OutgoingCall.AboutCreatedOrganization(Guid.NewGuid()))
        {
            await downstream.CallAsync(cancellationToken);
        }

        return ReadOneResponse(new Probe { Id = "creates-two", ActingUser = context.UserId });
    }

    [StandardReadOne("creates-undeclared")]
    [Authorization(Organization = ContextRequirement.Forbidden, User = ContextRequirement.Required)]
    public static async Task<ResourceDocument<Probe>> GetCreatesUndeclaredProbe(
        IContext context,
        DownstreamClient downstream,
        CancellationToken cancellationToken)
    {
        using (Bitwarden.Server.Sdk.Client.OutgoingCall.AboutCreatedOrganization(Probes.CreatedOrganization))
        {
            await downstream.CallAsync(cancellationToken);
        }

        return ReadOneResponse(new Probe { Id = "creates-undeclared", ActingUser = context.UserId });
    }

    [StandardReadOne("send")]
    [Authorization(Scope = SessionHost.SendScope, User = ContextRequirement.Forbidden, Organization = ContextRequirement.Forbidden)]
    [AcceptsSendCredential]
    public static ResourceDocument<Probe> GetSendProbe(IContext context, ClaimsPrincipal user) =>
        ReadOneResponse(new Probe { Id = "send", ActingUser = context.UserId, Note = SendCredential.SendId(user) });

    [StandardReadOne("any-scope")]
    [Authorization(User = ContextRequirement.Optional)]
    [AnyScope(SessionHost.Scope, SessionHost.OtherScope)]
    public static ResourceDocument<Probe> GetAnyScopeProbe(IContext context, ClaimsPrincipal user) =>
        ReadOneResponse(new Probe
        {
            Id = "any-scope",
            ActingUser = context.UserId,
            Note = $"{CallerScopes.Holds(user, SessionHost.Scope)} {CallerScopes.Holds(user, SessionHost.OtherScope)}",
        });

    [StandardCreate]
    public static ResourceDocument<Probe> CreateProbe(ResourceDocument<Probe> request, IContext context) =>
        CreateResponse(request.Data with { Id = Guid.NewGuid().ToString(), ActingUser = context.UserId });

    [StandardAction(template: "current")]
    public static void Mark()
    {
    }
}

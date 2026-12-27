using System.Collections.Concurrent;
using Bitwarden.Server.Sdk.Authorization;
using Microsoft.AspNetCore.Http;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

// By default a person holds what their session names, in the role None, which authorizes nothing.
public sealed class ProbeStanding : ICurrentStanding
{
    private readonly HttpContextAccessor _accessor = new();
    private readonly ConcurrentDictionary<(Guid, Guid), MemberStanding?> _memberships = new();
    private readonly ConcurrentDictionary<Guid, Guid?> _providers = new();
    private readonly ConcurrentDictionary<(Guid, Guid), ProviderRole?> _staff = new();
    private int _reads;

    public int Reads => _reads;

    public void Member(Guid person, Guid organization, MemberStanding? standing) => _memberships[(person, organization)] = standing;

    public void ProviderOf(Guid organization, Guid? provider) => _providers[organization] = provider;

    public void Staff(Guid person, Guid provider, ProviderRole? role) => _staff[(person, provider)] = role;

    public Task<MemberStanding?> MembershipAsync(Guid person, Guid organization, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _reads);
        return Task.FromResult(_memberships.TryGetValue((person, organization), out var set) ? set : MemberStanding.Of(OrganizationRole.None));
    }

    public Task<Guid?> ProviderOfAsync(Guid organization, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _reads);
        return Task.FromResult(_providers.TryGetValue(organization, out var set)
            ? set
            : Guid.TryParse(_accessor.HttpContext?.User.FindFirst("provider")?.Value, out var provider) ? provider : (Guid?)null);
    }

    public Task<ProviderRole?> ProviderRoleAsync(Guid person, Guid provider, CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _reads);
        return Task.FromResult(_staff.TryGetValue((person, provider), out var set) ? set : ProviderRole.None);
    }
}

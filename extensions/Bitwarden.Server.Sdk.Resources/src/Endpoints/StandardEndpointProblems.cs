using System.Reflection;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// What was wrong with the service's endpoints, found while they were built and reported
/// together when the service starts.
/// </summary>
/// <remarks>
/// Collected rather than thrown where found, so one start names everything that needs
/// changing. A set, because the framework builds each endpoint more than once. Each problem is
/// kept with the handler it was found on, because route builders that share a service provider
/// share this one instance: a check reports only the problems of the handlers its builder maps.
/// </remarks>
internal sealed class StandardEndpointProblems
{
    private readonly HashSet<(MethodInfo Handler, string Problem)> _problems = [];
    private readonly List<(MethodInfo Handler, string Problem)> _ordered = [];

    public void Add(MethodInfo handler, string problem)
    {
        lock (_problems)
        {
            if (_problems.Add((handler, problem)))
            {
                _ordered.Add((handler, problem));
            }
        }
    }

    /// <summary>
    /// Every problem found, on any handler, in the order found.
    /// </summary>
    public IReadOnlyList<string> All
    {
        get
        {
            lock (_problems)
            {
                return [.. _ordered.Select(each => each.Problem).Distinct()];
            }
        }
    }

    /// <summary>
    /// The problems found on <paramref name="handlers"/>, in the order they were found.
    /// </summary>
    public IReadOnlyList<string> Of(IReadOnlySet<MethodInfo> handlers)
    {
        lock (_problems)
        {
            return [.. _ordered.Where(each => handlers.Contains(each.Handler)).Select(each => each.Problem).Distinct()];
        }
    }
}

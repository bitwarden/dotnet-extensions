using System.Reflection;

namespace Bitwarden.Server.Sdk.Resources.Endpoints;

/// <summary>
/// The problems found in the service's endpoints while they are built, reported together when the
/// service starts.
/// </summary>
/// <remarks>
/// Duplicates are dropped because the framework builds each endpoint more than once.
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

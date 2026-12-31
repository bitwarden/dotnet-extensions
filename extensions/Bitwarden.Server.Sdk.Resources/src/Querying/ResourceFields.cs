using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// Checks the fields a query expression names against those its resource marks filterable.
/// </summary>
internal static class ResourceFields
{
    /// <summary>
    /// Refuses an expression naming a field the resource does not mark filterable.
    /// </summary>
    /// <param name="query">The expression.</param>
    /// <param name="resource">The resource it filters.</param>
    /// <exception cref="InvalidRequestException">It names a field the resource does not mark filterable.</exception>
    public static void Require(Query query, Type resource)
    {
        var filterable = StoredFields.FilterableOf(resource);

        foreach (var named in Named(query.Root))
        {
            if (!filterable.ContainsKey(named))
            {
                throw new InvalidRequestException(
                    filterable.Count == 0
                        ? "This resource declares no fields an expression may name, so it cannot be filtered this way."
                        : "The filter names a field this resource may not be filtered on. The fields available are "
                          + $"{string.Join(", ", filterable.Keys.Order().Select(field => $"'{field}'"))}.",
                    "/filter");
            }
        }

        query.Resource = resource;
    }

    private static IEnumerable<string> Named(QueryTerm term)
    {
        if (term.Operator == QueryOperator.Var && term.Field is { Length: > 0 } field)
        {
            yield return field;
        }

        foreach (var named in term.Terms.SelectMany(Named))
        {
            yield return named;
        }
    }
}

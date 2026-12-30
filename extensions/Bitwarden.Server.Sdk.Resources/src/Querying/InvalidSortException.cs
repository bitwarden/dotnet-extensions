using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A sort the operation cannot apply.
/// </summary>
/// <param name="value">What the caller sent.</param>
/// <param name="problem">Why it cannot be applied, without quoting what the caller sent.</param>
/// <param name="allowed">The published names of the fields the collection does sort by.</param>
public sealed class InvalidSortException(string value, string problem, IReadOnlyList<string> allowed)
    : Exception($"'{Sort.Parameter}' cannot be applied: {problem}."), IProvideErrors
{
    /// <inheritdoc />
    public IReadOnlyList<Error> Errors =>
    [
        new()
        {
            Status = "422",
            Code = ErrorCodes.InvalidValue,
            Title = ErrorTitles.InvalidValue,
            Detail = $"'{value}' cannot be used to sort: {problem}. {Offer()}",
            Source = new ErrorSource { Parameter = Sort.Parameter },
        },
    ];

    private string Offer() =>
        allowed.Count == 0
            ? "This collection cannot be sorted."
            : $"Sortable fields are {string.Join(", ", allowed.Select(name => $"'{name}'"))}.";
}

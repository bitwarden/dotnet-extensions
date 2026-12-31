using Bitwarden.Server.Sdk.Errors;

namespace Bitwarden.Server.Sdk.Resources.Querying;

/// <summary>
/// A sparse fieldset naming something that is not one of the resource's attributes.
/// </summary>
/// <param name="attribute">The name that matched no attribute.</param>
public sealed class InvalidFieldsException(string attribute)
    : Exception($"The '{Parameter}' parameter names something that is not one of the resource's attributes."),
        IProvideErrors
{
    /// <summary>
    /// The query parameter a sparse fieldset is read from.
    /// </summary>
    internal const string Parameter = "fields";

    /// <inheritdoc />
    public IReadOnlyList<Error> Errors =>
    [
        new()
        {
            Status = "422",
            Code = ErrorCodes.InvalidValue,
            Title = ErrorTitles.InvalidValue,
            Detail = $"The '{Parameter}' parameter names '{attribute}', which is not one of the resource's attributes.",
            Source = new ErrorSource { Parameter = Parameter },
        },
    ];
}

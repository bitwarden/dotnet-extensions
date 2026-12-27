using System.ComponentModel.DataAnnotations;

namespace Bitwarden.Server.Sdk.Service.Tests.TestHost;

public sealed record ParityInput : IValidatableObject
{
    public string Subject { get; init; } = null!;

    [Range(1, 10)]
    public int Count { get; init; }

    [EmailAddress]
    public string? Email { get; init; }

    public ParityAddress? Address { get; init; }

    public List<ParityAddress>? Items { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Count == 7)
        {
            yield return new ValidationResult("Seven is not allowed.", [nameof(Count)]);
        }
    }
}

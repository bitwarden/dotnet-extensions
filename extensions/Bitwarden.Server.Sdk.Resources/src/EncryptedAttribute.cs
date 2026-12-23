using System.ComponentModel.DataAnnotations;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Declares that a string member holds Protected Data, ciphertext that only a client can read, and its maximum length.
/// </summary>
/// <remarks>
/// Replaces a resource's default string limit. Nothing is decrypted.
/// </remarks>
[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field | AttributeTargets.Parameter, AllowMultiple = false)]
public sealed class EncryptedAttribute : ValidationAttribute
{
    /// <summary>
    /// Declares a member that holds Protected Data of at most <paramref name="maxLength"/> characters.
    /// </summary>
    /// <param name="maxLength">The longest value accepted, in characters.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxLength"/> is not positive.</exception>
    public EncryptedAttribute(int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxLength);
        MaxLength = maxLength;
    }

    /// <summary>
    /// The longest value accepted, in characters.
    /// </summary>
    public int MaxLength { get; }

    /// <summary>
    /// Whether the value must also be shaped like an encrypted string, as <see cref="IEncryptedStringFormat"/> decides.
    /// </summary>
    public bool WellFormed { get; set; }

    /// <inheritdoc />
    /// <remarks>
    /// Checks only the length. A null value is valid.
    /// </remarks>
    /// <exception cref="InvalidOperationException"><see cref="WellFormed"/> is set.</exception>
    public override bool IsValid(object? value)
    {
        if (WellFormed)
        {
            throw new InvalidOperationException(
                "[Encrypted(WellFormed = true)] checks the shape with the request's services. Validate with a ValidationContext.");
        }

        return value switch
        {
            null => true,
            string text => text.Length <= MaxLength,
            _ => false,
        };
    }

    /// <inheritdoc />
    public override string FormatErrorMessage(string name) =>
        $"The field {name} must be an encrypted string of at most {MaxLength} characters.";

    /// <summary>
    /// The message refusing a value that is not shaped like an encrypted string.
    /// </summary>
    /// <param name="name">The member's name.</param>
    public static string FormatMalformedMessage(string name) => $"{name} is not a valid encrypted string.";

    /// <inheritdoc />
    /// <remarks>
    /// A null value is valid. With <see cref="WellFormed"/>, the shape is checked before the length.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <see cref="WellFormed"/> is set and <paramref name="validationContext"/>'s services hold no
    /// <see cref="IEncryptedStringFormat"/>.
    /// </exception>
    protected override ValidationResult? IsValid(object? value, ValidationContext validationContext)
    {
        ArgumentNullException.ThrowIfNull(validationContext);

        if (value is null)
        {
            return ValidationResult.Success;
        }

        var text = value as string;
        string[]? members = validationContext.MemberName is { } member ? [member] : null;

        if (WellFormed && (text is null || !FormatOf(validationContext).IsWellFormed(text)))
        {
            return new ValidationResult(FormatMalformedMessage(validationContext.DisplayName), members);
        }

        return text is not null && text.Length <= MaxLength
            ? ValidationResult.Success
            : new ValidationResult(FormatErrorMessage(validationContext.DisplayName), members);
    }

    private static IEncryptedStringFormat FormatOf(ValidationContext validationContext) =>
        validationContext.GetService(typeof(IEncryptedStringFormat)) as IEncryptedStringFormat
        ?? throw new InvalidOperationException(
            $"[Encrypted(WellFormed = true)] needs an {nameof(IEncryptedStringFormat)} in the service's services. "
            + "Bitwarden.Server.Sdk.Service registers one; a host built without it calls AddEncryptedStringFormat().");
}

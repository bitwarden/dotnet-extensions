using System.ComponentModel.DataAnnotations;

namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Declares that a string member holds Protected Data, ciphertext that only a client can read, and
/// how long it may be.
/// </summary>
/// <remarks>
/// <para>
/// An encrypted string carries its encryption type, an initialization vector, the ciphertext and a
/// MAC, so even a short secret is longer than a typical default string limit. This attribute
/// replaces that limit with an explicit bound, which only the author of the resource can choose.
/// </para>
/// <para>
/// Nothing is decrypted. The length is checked, and, with <see cref="WellFormed"/>, the shape, through the
/// <see cref="IEncryptedStringFormat"/> the request's services hold.
/// </para>
/// </remarks>
/// <example>
/// <code>
/// [Encrypted(1_000_000)]
/// public required string Data { get; init; }
/// </code>
/// </example>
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
    /// Whether the value must also be shaped like an encrypted string (<see cref="IEncryptedStringFormat"/>).
    /// A malformed value is refused with the message <c>{name} is not a valid encrypted string.</c>
    /// </summary>
    public bool WellFormed { get; set; }

    /// <inheritdoc />
    /// <remarks>
    /// A null value is valid. Whether a member may be absent is left to its nullability. Only the length is checked
    /// here: the shape needs the request's services, which only the overload taking a <see cref="ValidationContext"/>
    /// has.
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
    /// <remarks>
    /// With <see cref="WellFormed"/>, a value that is not shaped like an encrypted string, or is not a
    /// string at all, is refused as malformed, even when it is also too long. Otherwise a refused value
    /// is refused for its length.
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

    /// <inheritdoc />
    public override string FormatErrorMessage(string name) =>
        $"The field {name} must be an encrypted string of at most {MaxLength} characters.";

    /// <summary>
    /// The message refusing a value that is not shaped like an encrypted string.
    /// </summary>
    /// <param name="name">The member's name.</param>
    public static string FormatMalformedMessage(string name) => $"{name} is not a valid encrypted string.";

    private static IEncryptedStringFormat FormatOf(ValidationContext validationContext) =>
        validationContext.GetService(typeof(IEncryptedStringFormat)) as IEncryptedStringFormat
        ?? throw new InvalidOperationException(
            $"[Encrypted(WellFormed = true)] needs an {nameof(IEncryptedStringFormat)} in the service's services. "
            + "Bitwarden.Server.Sdk.Service registers one; a host built without it calls AddEncryptedStringFormat().");
}

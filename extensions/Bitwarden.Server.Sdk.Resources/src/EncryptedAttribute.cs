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
    /// Ignored when <see cref="UnsignedSharedKey"/> is set.
    /// </summary>
    public bool WellFormed { get; set; }

    /// <summary>
    /// Whether the value must be shaped like an unsigned shared key, as <see cref="IUnsignedSharedKeyFormat"/> decides,
    /// instead of an encrypted string. The default check refuses a key of over 10,000 characters, whatever
    /// <see cref="MaxLength"/> is.
    /// </summary>
    public bool UnsignedSharedKey { get; set; }

    private string ShapeName => UnsignedSharedKey ? nameof(UnsignedSharedKey) : nameof(WellFormed);

    /// <inheritdoc />
    /// <remarks>
    /// Checks only the length. A null value is valid.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// <see cref="WellFormed"/> or <see cref="UnsignedSharedKey"/> is set.
    /// </exception>
    public override bool IsValid(object? value)
    {
        if (WellFormed || UnsignedSharedKey)
        {
            throw new InvalidOperationException(
                $"[Encrypted({ShapeName} = true)] checks the shape with the request's services. Validate with a ValidationContext.");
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
        $"The field {name} must be {(UnsignedSharedKey ? "an unsigned shared key" : "an encrypted string")} of at most {MaxLength} characters.";

    /// <summary>
    /// The message refusing a value that is not shaped like an encrypted string.
    /// </summary>
    /// <param name="name">The member's name.</param>
    public static string FormatMalformedMessage(string name) => $"{name} is not a valid encrypted string.";

    /// <inheritdoc />
    /// <remarks>
    /// A null value is valid. With <see cref="WellFormed"/> or <see cref="UnsignedSharedKey"/>, the shape is checked
    /// before the length.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    /// The shape is checked and <paramref name="validationContext"/>'s services hold no
    /// <see cref="IEncryptedStringFormat"/> or <see cref="IUnsignedSharedKeyFormat"/> to check it with.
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

        if (UnsignedSharedKey)
        {
            if (text is null || !FormatOf<IUnsignedSharedKeyFormat>(validationContext).IsWellFormed(text))
            {
                return new ValidationResult(FormatMalformedKeyMessage(validationContext.DisplayName), members);
            }
        }
        else if (WellFormed && (text is null || !FormatOf<IEncryptedStringFormat>(validationContext).IsWellFormed(text)))
        {
            return new ValidationResult(FormatMalformedMessage(validationContext.DisplayName), members);
        }

        return text is not null && text.Length <= MaxLength
            ? ValidationResult.Success
            : new ValidationResult(FormatErrorMessage(validationContext.DisplayName), members);
    }

    private static string FormatMalformedKeyMessage(string name) => $"{name} is not a valid unsigned shared key.";

    private T FormatOf<T>(ValidationContext validationContext)
        where T : class =>
        validationContext.GetService(typeof(T)) as T
        ?? throw new InvalidOperationException(
            $"[Encrypted({ShapeName} = true)] needs an {typeof(T).Name} in the service's services. "
            + "Bitwarden.Server.Sdk.Service registers one; a host built without it calls AddEncryptedStringFormat().");
}

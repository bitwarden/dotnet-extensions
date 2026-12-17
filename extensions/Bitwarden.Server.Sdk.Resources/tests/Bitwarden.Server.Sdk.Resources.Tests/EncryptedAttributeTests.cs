using System.ComponentModel.DataAnnotations;

namespace Bitwarden.Server.Sdk.Resources.Tests;

/// <summary>
/// <see cref="EncryptedAttribute"/> holds a value to its length bound, and, when <c>WellFormed</c> is set, to an
/// encrypted string's shape through the <see cref="IEncryptedStringFormat"/> the services hold (see
/// <see cref="EncryptedStringFormatTests"/>), refusing a malformed value with its own message. The values are
/// made-up placeholders that protect nothing.
/// </summary>
public sealed class EncryptedAttributeTests
{
    private const string WellFormedValue = "2.AAAAAAAAAAAAAAAAAAAAAA==|AAAA|AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_NoPositiveBound_ThrowsNamingIt(int maxLength)
    {
        var actual = Assert.Throws<ArgumentOutOfRangeException>(() => new EncryptedAttribute(maxLength));

        Assert.Equal("maxLength", actual.ParamName);
    }

    [Fact]
    public void Constructor_PositiveBound_IsTheMaxLength()
    {
        Assert.Equal(10, new EncryptedAttribute(10).MaxLength);
    }

    [Fact]
    public void IsValid_Absent_IsLeftToNullability()
    {
        Assert.True(new EncryptedAttribute(10).IsValid(null));
    }

    [Theory]
    [InlineData(10, true)]
    [InlineData(11, false)]
    public void IsValid_AString_IsHeldToTheBound(int length, bool valid)
    {
        Assert.Equal(valid, new EncryptedAttribute(10).IsValid(new string('a', length)));
    }

    [Fact]
    public void IsValid_NotAString_IsRefused()
    {
        Assert.False(new EncryptedAttribute(10).IsValid(42));
    }

    [Fact]
    public void IsValid_NotWellFormedByDefault_ChecksOnlyTheLength()
    {
        Assert.True(new EncryptedAttribute(100).IsValid("not encrypted"));
    }

    [Fact]
    public void IsValid_WellFormedWithoutServices_ThrowsSayingToValidateWithAContext()
    {
        var attribute = new EncryptedAttribute(1000) { WellFormed = true };

        var actual = Assert.Throws<InvalidOperationException>(() => attribute.IsValid(WellFormedValue));

        Assert.Equal(
            "[Encrypted(WellFormed = true)] checks the shape with the request's services. Validate with a ValidationContext.",
            actual.Message);
    }

    [Fact]
    public void FormatErrorMessage_NamesTheFieldAndTheBound()
    {
        Assert.Equal(
            "The field notes must be an encrypted string of at most 10 characters.",
            new EncryptedAttribute(10).FormatErrorMessage("notes"));
    }

    [Theory]
    [InlineData(WellFormedValue, true)]
    [InlineData("not encrypted", false)]
    [InlineData("2.project|name|mac", false)]
    public void GetValidationResult_WellFormed_HoldsTheValueToAnEncryptedStringsShape(string value, bool valid)
    {
        var attribute = new EncryptedAttribute(1000) { WellFormed = true };

        var result = attribute.GetValidationResult(value, Context());

        Assert.Equal(valid, result == ValidationResult.Success);
    }

    [Fact]
    public void GetValidationResult_WellFormed_AsksTheRegisteredFormat()
    {
        var attribute = new EncryptedAttribute(1000) { WellFormed = true };
        var context = new ValidationContext(new object(), new Services(new AcceptsOnly("any shape at all")), items: null)
        {
            DisplayName = "Value",
            MemberName = "Value",
        };

        Assert.Equal(ValidationResult.Success, attribute.GetValidationResult("any shape at all", context));
        Assert.Equal(
            "Value is not a valid encrypted string.",
            attribute.GetValidationResult(WellFormedValue, context)?.ErrorMessage);
    }

    [Fact]
    public void GetValidationResult_WellFormedWithNoFormatRegistered_ThrowsNamingTheRegistration()
    {
        var attribute = new EncryptedAttribute(1000) { WellFormed = true };
        var context = new ValidationContext(new object(), new Services(format: null), items: null)
        {
            DisplayName = "Value",
            MemberName = "Value",
        };

        var actual = Assert.Throws<InvalidOperationException>(() => attribute.GetValidationResult(WellFormedValue, context));

        Assert.Equal(
            "[Encrypted(WellFormed = true)] needs an IEncryptedStringFormat in the service's services. "
            + "Bitwarden.Server.Sdk.Service registers one; a host built without it calls AddEncryptedStringFormat().",
            actual.Message);
    }

    [Fact]
    public void GetValidationResult_NotWellFormedWithNoFormatRegistered_ChecksTheLength()
    {
        var attribute = new EncryptedAttribute(5);
        var context = new ValidationContext(new object(), new Services(format: null), items: null)
        {
            DisplayName = "Value",
            MemberName = "Value",
        };

        Assert.Equal(ValidationResult.Success, attribute.GetValidationResult("short", context));
    }

    [Fact]
    public void GetValidationResult_Malformed_IsRefusedAsNotAValidEncryptedString()
    {
        var attribute = new EncryptedAttribute(1000) { WellFormed = true };

        var result = attribute.GetValidationResult("not encrypted", Context());

        Assert.Equal("Value is not a valid encrypted string.", result?.ErrorMessage);
        Assert.Equal(["Value"], result?.MemberNames);
    }

    [Fact]
    public void GetValidationResult_WellFormedButTooLong_IsRefusedForItsLength()
    {
        var attribute = new EncryptedAttribute(10) { WellFormed = true };

        var result = attribute.GetValidationResult(WellFormedValue, Context());

        Assert.Equal("The field Value must be an encrypted string of at most 10 characters.", result?.ErrorMessage);
    }

    [Fact]
    public void GetValidationResult_Valid_IsSuccess()
    {
        var attribute = new EncryptedAttribute(1000) { WellFormed = true };

        Assert.Equal(ValidationResult.Success, attribute.GetValidationResult(WellFormedValue, Context()));
    }

    [Fact]
    public void GetValidationResult_MalformedAndTooLong_IsRefusedAsMalformed()
    {
        var attribute = new EncryptedAttribute(5) { WellFormed = true };

        var result = attribute.GetValidationResult("not encrypted at all", Context());

        Assert.Equal("Value is not a valid encrypted string.", result?.ErrorMessage);
    }

    [Fact]
    public void GetValidationResult_WellFormedAndNotAString_IsRefusedAsMalformed()
    {
        var attribute = new EncryptedAttribute(5) { WellFormed = true };

        var result = attribute.GetValidationResult(42, Context());

        Assert.Equal("Value is not a valid encrypted string.", result?.ErrorMessage);
    }

    [Fact]
    public void GetValidationResult_NotAString_IsRefusedForItsLength()
    {
        var result = new EncryptedAttribute(5).GetValidationResult(42, Context());

        Assert.Equal("The field Value must be an encrypted string of at most 5 characters.", result?.ErrorMessage);
    }

    [Fact]
    public void GetValidationResult_NoMemberName_NamesNoMember()
    {
        var attribute = new EncryptedAttribute(1000) { WellFormed = true };
        var context = new ValidationContext(new object(), new Services(new EncryptedStringFormat()), items: null)
        {
            DisplayName = "Value",
        };

        var result = attribute.GetValidationResult("not encrypted", context);

        Assert.Empty(result?.MemberNames ?? ["missing result"]);
    }

    [Fact]
    public void GetValidationResult_NullWellFormed_IsSuccessWithoutAskingTheFormat()
    {
        var attribute = new EncryptedAttribute(5) { WellFormed = true };
        var context = new ValidationContext(new object(), new Services(format: null), items: null) { DisplayName = "Value" };

        Assert.Equal(ValidationResult.Success, attribute.GetValidationResult(null, context));
    }

    [Fact]
    public void GetValidationResult_TooLongWithoutTheShape_IsRefusedForItsLength()
    {
        var result = new EncryptedAttribute(5).GetValidationResult("not encrypted", Context());

        Assert.Equal("The field Value must be an encrypted string of at most 5 characters.", result?.ErrorMessage);
    }

    public static TheoryData<object?, int> ValueKinds => new()
    {
        { null, 5 },
        { "", 5 },
        { "x", 5 },
        { "not encrypted", 5 },
        { "not encrypted", 1000 },
        { WellFormedValue, 10 },
        { 42, 5 },
        { 'x', 5 },
    };

    [Theory]
    [MemberData(nameof(ValueKinds))]
    public void GetValidationResult_AnyValue_AgreesWithIsValid(object? value, int maxLength)
    {
        var attribute = new EncryptedAttribute(maxLength);

        var result = attribute.GetValidationResult(value, Context());

        Assert.Equal(attribute.IsValid(value), result == ValidationResult.Success);
    }

    private static ValidationContext Context() =>
        new(new object(), new Services(new EncryptedStringFormat()), items: null) { DisplayName = "Value", MemberName = "Value" };

    private sealed class Services(IEncryptedStringFormat? format) : IServiceProvider
    {
        public object? GetService(Type serviceType) => serviceType == typeof(IEncryptedStringFormat) ? format : null;
    }

    private sealed class AcceptsOnly(string accepted) : IEncryptedStringFormat
    {
        public bool IsWellFormed(string value) => value == accepted;
    }
}

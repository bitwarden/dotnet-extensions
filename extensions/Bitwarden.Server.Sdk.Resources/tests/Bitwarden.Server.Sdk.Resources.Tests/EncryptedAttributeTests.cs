using System.ComponentModel.DataAnnotations;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class EncryptedAttributeTests
{
    private const string WellFormedValue = "2.AAAAAAAAAAAAAAAAAAAAAA==|AAAA|AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA=";
    private const string UnsignedSharedKeyValue = "4.AAAA";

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
    [InlineData(0)]
    [InlineData(-1)]
    public void Constructor_MaxLengthNotPositive_ThrowsNamingIt(int maxLength)
    {
        var actual = Assert.Throws<ArgumentOutOfRangeException>(() => new EncryptedAttribute(maxLength));

        Assert.Equal("maxLength", actual.ParamName);
    }

    [Fact]
    public void IsValid_Null_IsTrue()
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
    public void IsValid_WellFormedWithoutServices_ThrowsSayingToValidateWithAContext()
    {
        var attribute = new EncryptedAttribute(1000) { WellFormed = true };

        var actual = Assert.Throws<InvalidOperationException>(() => attribute.IsValid(WellFormedValue));

        Assert.Equal(
            "[Encrypted(WellFormed = true)] checks the shape with the request's services. Validate with a ValidationContext.",
            actual.Message);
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
    public void GetValidationResult_ContextWithNoMemberName_ResultNamesNoMember()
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

    [Theory]
    [MemberData(nameof(ValueKinds))]
    public void GetValidationResult_AnyValue_AgreesWithIsValid(object? value, int maxLength)
    {
        var attribute = new EncryptedAttribute(maxLength);

        var result = attribute.GetValidationResult(value, Context());

        Assert.Equal(attribute.IsValid(value), result == ValidationResult.Success);
    }

    [Fact]
    public void IsValid_UnsignedSharedKeyWithoutServices_ThrowsSayingToValidateWithAContext()
    {
        var attribute = new EncryptedAttribute(1000) { UnsignedSharedKey = true };

        var actual = Assert.Throws<InvalidOperationException>(() => attribute.IsValid(UnsignedSharedKeyValue));

        Assert.Equal(
            "[Encrypted(UnsignedSharedKey = true)] checks the shape with the request's services. Validate with a ValidationContext.",
            actual.Message);
    }

    [Fact]
    public void GetValidationResult_UnsignedSharedKey_AcceptsOne()
    {
        var attribute = new EncryptedAttribute(1000) { UnsignedSharedKey = true };

        Assert.Equal(ValidationResult.Success, attribute.GetValidationResult(UnsignedSharedKeyValue, Context()));
    }

    [Theory]
    [InlineData(WellFormedValue)]
    [InlineData(42)]
    public void GetValidationResult_UnsignedSharedKeyAndAnotherValue_IsRefusedAsNotAValidUnsignedSharedKey(object value)
    {
        var attribute = new EncryptedAttribute(1000) { UnsignedSharedKey = true };

        var result = attribute.GetValidationResult(value, Context());

        Assert.Equal("Value is not a valid unsigned shared key.", result?.ErrorMessage);
        Assert.Equal(["Value"], result?.MemberNames);
    }

    [Fact]
    public void GetValidationResult_UnsignedSharedKey_AsksTheRegisteredFormat()
    {
        var attribute = new EncryptedAttribute(1000) { UnsignedSharedKey = true };
        var context = new ValidationContext(new object(), new Services(format: null, new AcceptsOnly("any shape at all")), items: null)
        {
            DisplayName = "Value",
        };

        Assert.Equal(ValidationResult.Success, attribute.GetValidationResult("any shape at all", context));
        Assert.Equal(
            "Value is not a valid unsigned shared key.",
            attribute.GetValidationResult(UnsignedSharedKeyValue, context)?.ErrorMessage);
    }

    [Fact]
    public void GetValidationResult_UnsignedSharedKeyAndWellFormed_ChecksForAnUnsignedSharedKey()
    {
        var attribute = new EncryptedAttribute(1000) { UnsignedSharedKey = true, WellFormed = true };

        Assert.Equal(ValidationResult.Success, attribute.GetValidationResult(UnsignedSharedKeyValue, Context()));
    }

    [Fact]
    public void GetValidationResult_UnsignedSharedKeyTooLong_IsRefusedForItsLength()
    {
        var attribute = new EncryptedAttribute(5) { UnsignedSharedKey = true };

        var result = attribute.GetValidationResult(UnsignedSharedKeyValue, Context());

        Assert.Equal("The field Value must be an unsigned shared key of at most 5 characters.", result?.ErrorMessage);
    }

    [Fact]
    public void GetValidationResult_NullUnsignedSharedKey_IsSuccess()
    {
        var attribute = new EncryptedAttribute(5) { UnsignedSharedKey = true };

        Assert.Equal(ValidationResult.Success, attribute.GetValidationResult(null, Context()));
    }

    [Fact]
    public void GetValidationResult_UnsignedSharedKeyWithNoFormatRegistered_ThrowsNamingTheRegistration()
    {
        var attribute = new EncryptedAttribute(1000) { UnsignedSharedKey = true };
        var context = new ValidationContext(new object(), new Services(new EncryptedStringFormat()), items: null)
        {
            DisplayName = "Value",
        };

        var actual = Assert.Throws<InvalidOperationException>(
            () => attribute.GetValidationResult(UnsignedSharedKeyValue, context));

        Assert.Equal(
            "[Encrypted(UnsignedSharedKey = true)] needs an IUnsignedSharedKeyFormat in the service's services. "
            + "Bitwarden.Server.Sdk.Service registers one; a host built without it calls AddEncryptedStringFormat().",
            actual.Message);
    }

    private static ValidationContext Context() =>
        new(new object(), new Services(new EncryptedStringFormat(), new UnsignedSharedKeyFormat()), items: null) { DisplayName = "Value", MemberName = "Value" };

    private sealed class Services(IEncryptedStringFormat? format, IUnsignedSharedKeyFormat? keyFormat = null) : IServiceProvider
    {
        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(IEncryptedStringFormat))
            {
                return format;
            }

            return serviceType == typeof(IUnsignedSharedKeyFormat) ? keyFormat : null;
        }
    }

    private sealed class AcceptsOnly(string accepted) : IEncryptedStringFormat, IUnsignedSharedKeyFormat
    {
        public bool IsWellFormed(string value) => value == accepted;
    }
}

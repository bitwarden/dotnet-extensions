using System.ComponentModel;
using System.Globalization;
using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

public sealed class FilterBindingTests
{
    private const string Parameter = "filter[id]";

    [Fact]
    public void Bind_NotAFilter_IsAWiringError()
    {
        var actual = Assert.Throws<InvalidOperationException>(() => FilterBinding.Bind(typeof(int), "id", Query("1")));

        Assert.Equal("'id' is bound as a filter but is not a Filter<T>.", actual.Message);
    }

    [Fact]
    public void Bind_OneValue_IsTrimmedAndConverted()
    {
        var actual = (Filter<int>)FilterBinding.Bind(typeof(Filter<int>), "id", Query(" 7 "))!;

        Assert.Equal(7, actual.Value);
    }

    // Taken whole, as the standards say a single-valued parameter is.
    [Fact]
    public void Bind_OneTextValueWithACommaInIt_KeepsTheComma()
    {
        var actual = (Filter<string>)FilterBinding.Bind(typeof(Filter<string>), "id", Query("Smith, Jr"))!;

        Assert.Equal("Smith, Jr", actual.Value);
    }

    [Fact]
    public void Bind_OneValueSentTwice_IsRefused()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<int>), "id", Query("1", "2")));

        Assert.Equal("'filter[id]' accepts one value, not '1,2'.", Assert.Single(actual.Errors).Detail);
        Assert.Equal(Parameter, Assert.Single(actual.Errors).Source!.Parameter);
    }

    [Fact]
    public void Bind_OneValueThatWillNotConvertAndHasACommaInIt_SaysItTakesOne()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<int>), "id", Query("1,2")));

        Assert.Equal("'filter[id]' accepts one value, not '1,2'.", Assert.Single(actual.Errors).Detail);
    }

    [Theory]
    [InlineData(typeof(Filter<Guid>), "expects an identifier")]
    [InlineData(typeof(Filter<int>), "expects an int32")]
    [InlineData(typeof(Filter<DateTimeOffset>), "expects a datetimeoffset")]
    public void Bind_OneValueThatWillNotConvert_NamesTheTypeWithTheRightArticle(Type filter, string expected)
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(filter, "id", Query("x")));

        Assert.Equal($"'filter[id]' {expected}, not 'x'.", Assert.Single(actual.Errors).Detail);
        Assert.Equal(Parameter, Assert.Single(actual.Errors).Source!.Parameter);
    }

    [Theory]
    [InlineData(typeof(Filter<DateTime>), "expects a datetime")]
    [InlineData(typeof(Filter<DateTimeOffset>), "expects a datetimeoffset")]
    [InlineData(typeof(Filter<DateOnly>), "expects a dateonly")]
    public void Bind_EmptyDate_IsRefused(Type filter, string expected)
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(filter, "id", Query("")));

        Assert.Equal($"'filter[id]' {expected}, not ''.", Assert.Single(actual.Errors).Detail);
    }

    [Fact]
    public void Bind_TextWithANul_IsRefused()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<string>), "id", Query("a\0")));

        Assert.Equal("'filter[id]' expects a string, not 'a\0'.", Assert.Single(actual.Errors).Detail);
    }

    [Fact]
    public void Bind_EmptyText_IsKept()
    {
        var actual = (Filter<string>)FilterBinding.Bind(typeof(Filter<string>), "id", Query(""))!;

        Assert.Equal(string.Empty, actual.Value);
    }

    [Fact]
    public void Bind_EmptyValueOfATypeWithItsOwnConverter_IsLeftToTheConverter()
    {
        var actual = (Filter<Term>)FilterBinding.Bind(typeof(Filter<Term>), "id", Query(string.Empty))!;

        Assert.Equal(new Term(string.Empty), actual.Value);
    }

    [Fact]
    public void Bind_TimeSpanOutOfRange_IsRefused()
    {
        var actual = Assert.Throws<InvalidFilterException>(
            () => FilterBinding.Bind(typeof(Filter<TimeSpan>), "id", Query("99999999999.00:00:00")));

        Assert.Equal("'filter[id]' expects a timespan, not '99999999999.00:00:00'.", Assert.Single(actual.Errors).Detail);
    }

    [Theory]
    [InlineData("2026-01-01T00:00:00Z")]
    [InlineData("2026-01-01T00:00:00")]
    [InlineData("2025-12-31T19:00:00-05:00")]
    public void Bind_DateTime_IsReadAsUtc(string value)
    {
        var actual = (Filter<DateTime>)FilterBinding.Bind(typeof(Filter<DateTime>), "id", Query(value))!;

        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), actual.Value);
        Assert.Equal(DateTimeKind.Utc, actual.Value.Kind);
    }

    [Fact]
    public void Bind_DateTimeRange_ReadsItsBoundsAsUtc()
    {
        var actual = (Filter<Range<DateTime>>)FilterBinding.Bind(
            typeof(Filter<Range<DateTime>>), "id", Query("[2026-01-01T00:00:00Z,2026-01-02T00:00:00Z)"))!;

        Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), actual.Value.Lower);
        Assert.Equal(DateTimeKind.Utc, actual.Value.Lower!.Value.Kind);
        Assert.Equal(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc), actual.Value.Upper);
        Assert.Equal(DateTimeKind.Utc, actual.Value.Upper!.Value.Kind);
    }

    [Fact]
    public void Bind_DateTimeOffsetWithoutAnOffset_IsReadAsUtc()
    {
        var actual = (Filter<DateTimeOffset>)FilterBinding.Bind(
            typeof(Filter<DateTimeOffset>), "id", Query("2026-01-01T00:00:00"))!;

        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), actual.Value);
        Assert.Equal(TimeSpan.Zero, actual.Value.Offset);
    }

    [Fact]
    public void Bind_DateTimeOffsetWithAnOffset_IsConvertedToUtc()
    {
        var actual = (Filter<DateTimeOffset>)FilterBinding.Bind(
            typeof(Filter<DateTimeOffset>), "id", Query("2026-01-01T00:00:00+05:30"))!;

        Assert.Equal(new DateTime(2025, 12, 31, 18, 30, 0), actual.Value.DateTime);
        Assert.Equal(TimeSpan.Zero, actual.Value.Offset);
    }

    [Fact]
    public void Bind_Enumeration_IsReadByItsPublishedName()
    {
        var actual = (Filter<Shade>)FilterBinding.Bind(typeof(Filter<Shade>), "id", Query("DARK_BLUE"))!;

        Assert.Equal(Shade.DarkBlue, actual.Value);
        var unpublished = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Shade>), "id", Query("DarkBlue")));

        Assert.Equal("'filter[id]' expects a shade, not 'DarkBlue'.", Assert.Single(unpublished.Errors).Detail);
    }

    [Fact]
    public void Bind_Many_ReadsRepeatedParametersAndCommasAlike_SkippingEmpties()
    {
        var actual = (Filter<string[]>)FilterBinding.Bind(typeof(Filter<string[]>), "id", Query("a,,b", @"c\,d"))!;

        Assert.Equal(["a", "b", "c,d"], actual.Value);
    }

    [Fact]
    public void Bind_ManyEndingInALoneBackslash_IsRefused()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<string[]>), "id", Query(@"a,b\")));

        Assert.Equal("'filter[id]' ends in a backslash that escapes nothing: 'a,b\\'. A backslash in a value is written \\\\.", Assert.Single(actual.Errors).Detail);
        Assert.Equal(Parameter, Assert.Single(actual.Errors).Source!.Parameter);
    }

    [Fact]
    public void Bind_Range_IsItsBoundsAndInclusivity()
    {
        var actual = (Filter<Range<int>>)FilterBinding.Bind(typeof(Filter<Range<int>>), "id", Query("[1,*)"))!;

        Assert.Equal(1, actual.Value.Lower);
        Assert.True(actual.Value.LowerInclusive);
        Assert.Null(actual.Value.Upper);
    }

    [Theory]
    [InlineData("1,5")]
    [InlineData("[x,5]")]
    [InlineData("[1,y]")]
    public void Bind_RangeThatIsNotOne_IsRefused(string value)
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Range<int>>), "id", Query(value)));

        Assert.Equal($"'filter[id]' expects a range such as [begin,end), with int32 bounds or * for no limit, not '{value}'.", Assert.Single(actual.Errors).Detail);
    }

    [Theory]
    [InlineData("[5,1]", "The lower bound is above the upper bound.")]
    [InlineData("[3,3)", "The bounds are equal and one excludes itself, so nothing is in range.")]
    public void Bind_RangeHoldingNoValues_IsRefused(string range, string reason)
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Range<int>>), "id", Query(range)));

        Assert.Equal($"'filter[id]' is '{range}', which describes no values: {reason}", Assert.Single(actual.Errors).Detail);
        Assert.Equal(Parameter, Assert.Single(actual.Errors).Source!.Parameter);
    }

    [Fact]
    public void Bind_RangeSentTwice_IsRefused()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Range<int>>), "id", Query("[1,2]", "[3,4]")));

        Assert.Equal("'filter[id]' accepts one value, not '[1,2],[3,4]'.", Assert.Single(actual.Errors).Detail);
    }

    private static QueryCollection Query(params string[] values) =>
        new(new Dictionary<string, StringValues> { [Parameter] = values });

    public enum Shade
    {
        Light,
        DarkBlue,
    }

    [TypeConverter(typeof(TermConverter))]
    private sealed record Term(string Text);

    private sealed class TermConverter : TypeConverter
    {
        public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
            new Term((string)value);
    }
}

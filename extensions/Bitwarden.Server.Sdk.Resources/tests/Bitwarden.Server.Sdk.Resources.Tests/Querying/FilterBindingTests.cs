using Bitwarden.Server.Sdk.Resources.Querying;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Bitwarden.Server.Sdk.Resources.Tests.Querying;

/// <summary>
/// <c>filter[name]</c> read from the query into the shape the handler declares: one value taken
/// whole, a list from repeated parameters or commas, or a range; and every value that cannot be
/// one of those refused at the parameter.
/// </summary>
public sealed class FilterBindingTests
{
    private const string Parameter = "filter[id]";

    [Fact]
    public void Bind_Absent_IsNull()
    {
        Assert.Null(FilterBinding.Bind(typeof(Filter<int>), "id", new QueryCollection()));
    }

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

        Assert.Equal("'filter[id]' accepts one value, not '1,2'.", actual.Message);
        Assert.Equal(Parameter, Assert.Single(actual.Errors).Source!.Parameter);
    }

    [Fact]
    public void Bind_OneValueThatWillNotConvertAndHasACommaInIt_SaysItTakesOne()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<int>), "id", Query("1,2")));

        Assert.Equal("'filter[id]' accepts one value, not '1,2'.", actual.Message);
    }

    [Fact]
    public void Bind_OneValueThatWillNotConvert_SaysWhatItExpects()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Guid>), "id", Query("x")));

        Assert.Equal("'filter[id]' expects an identifier, not 'x'.", actual.Message);
        Assert.Equal(Parameter, Assert.Single(actual.Errors).Source!.Parameter);
    }

    [Theory]
    [InlineData(typeof(Filter<Guid>), "expects an identifier")]
    [InlineData(typeof(Filter<int>), "expects an int32")]
    [InlineData(typeof(Filter<DateTimeOffset>), "expects a datetimeoffset")]
    public void Bind_OneValueThatWillNotConvert_NamesTheTypeWithTheRightArticle(Type filter, string expected)
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(filter, "id", Query("x")));

        Assert.Equal($"'filter[id]' {expected}, not 'x'.", actual.Message);
    }

    // By the name it is published under, not its CLR name.
    [Fact]
    public void Bind_Enumeration_IsReadByItsPublishedName()
    {
        var actual = (Filter<Shade>)FilterBinding.Bind(typeof(Filter<Shade>), "id", Query("DARK_BLUE"))!;

        Assert.Equal(Shade.DarkBlue, actual.Value);
        var unpublished = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Shade>), "id", Query("DarkBlue")));

        Assert.Equal("'filter[id]' expects a shade, not 'DarkBlue'.", unpublished.Message);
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

        Assert.Equal("'filter[id]' ends in a backslash that escapes nothing: 'a,b\\'. A backslash in a value is written \\\\.", actual.Message);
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

        Assert.Equal($"'filter[id]' expects a range such as [begin,end), with int32 bounds or * for no limit, not '{value}'.", actual.Message);
    }

    [Fact]
    public void Bind_RangeWhoseLowerBoundIsAboveItsUpper_IsRefused()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Range<int>>), "id", Query("[5,1]")));

        Assert.Equal("'filter[id]' is '[5,1]', which describes no values: The lower bound is above the upper bound.", actual.Message);
        Assert.Equal(Parameter, Assert.Single(actual.Errors).Source!.Parameter);
    }

    [Fact]
    public void Bind_RangeWhoseEqualBoundsExcludeThemselves_IsRefused()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Range<int>>), "id", Query("[3,3)")));

        Assert.Equal(
            "'filter[id]' is '[3,3)', which describes no values: The bounds are equal and one excludes itself, so nothing is in range.",
            actual.Message);
        Assert.Equal(Parameter, Assert.Single(actual.Errors).Source!.Parameter);
    }

    [Fact]
    public void Bind_RangeSentTwice_IsRefused()
    {
        var actual = Assert.Throws<InvalidFilterException>(() => FilterBinding.Bind(typeof(Filter<Range<int>>), "id", Query("[1,2]", "[3,4]")));

        Assert.Equal("'filter[id]' accepts one value, not '[1,2],[3,4]'.", actual.Message);
    }

    private static QueryCollection Query(params string[] values) =>
        new(new Dictionary<string, StringValues> { [Parameter] = values });

    public enum Shade
    {
        Light,
        DarkBlue,
    }
}

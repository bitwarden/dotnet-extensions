using System.Collections;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class DictionaryTypesTests
{
    [Theory]
    [InlineData(typeof(Dictionary<string, int>), true)]
    [InlineData(typeof(IDictionary<string, int>), true)]
    [InlineData(typeof(IReadOnlyDictionary<string, int>), true)]
    [InlineData(typeof(Hashtable), true)]
    [InlineData(typeof(List<KeyValuePair<string, int>>), false)]
    [InlineData(typeof(string), false)]
    public void IsDictionary_Type_OnlyADictionary(Type type, bool expected)
    {
        Assert.Equal(expected, DictionaryTypes.IsDictionary(type));
    }

    [Theory]
    [InlineData(typeof(Dictionary<string, int>), typeof(int))]
    [InlineData(typeof(IReadOnlyDictionary<string, Guid>), typeof(Guid))]
    [InlineData(typeof(Hashtable), null)]
    [InlineData(typeof(List<int>), null)]
    public void ValueTypeOf_Type_ItsValuesTypeOrNull(Type type, Type? expected)
    {
        Assert.Equal(expected, DictionaryTypes.ValueTypeOf(type));
    }
}

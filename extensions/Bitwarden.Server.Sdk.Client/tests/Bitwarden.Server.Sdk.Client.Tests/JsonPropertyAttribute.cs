namespace Bitwarden.Server.Sdk.Client.Tests;

// Stands in for Newtonsoft's attribute, which is recognized by name.
[AttributeUsage(AttributeTargets.Property)]
internal sealed class JsonPropertyAttribute(string propertyName) : Attribute
{
    public string PropertyName { get; } = propertyName;

    // Newtonsoft's Required enum as its number: 2 is Always.
    public int Required { get; set; }
}

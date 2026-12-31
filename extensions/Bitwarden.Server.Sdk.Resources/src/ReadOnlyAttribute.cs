namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Marks a member a caller may read but not set.
/// </summary>
/// <remarks>
/// <c>System.ComponentModel.ReadOnlyAttribute</c> also exists: a file importing both namespaces
/// must qualify the name.
/// </remarks>
[AttributeUsage(AttributeTargets.Property)]
public sealed class ReadOnlyAttribute : Attribute;

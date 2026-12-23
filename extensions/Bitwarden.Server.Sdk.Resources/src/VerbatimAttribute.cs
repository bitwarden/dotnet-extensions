namespace Bitwarden.Server.Sdk.Resources;

/// <summary>
/// Marks a string member the binding passes on as the caller sent it: not trimmed, and a blank
/// value kept rather than read as absent.
/// </summary>
/// <remarks>
/// Absent and <c>null</c> are still absent. The operation checks such a member itself.
/// </remarks>
[AttributeUsage(AttributeTargets.Property)]
public sealed class VerbatimAttribute : Attribute;

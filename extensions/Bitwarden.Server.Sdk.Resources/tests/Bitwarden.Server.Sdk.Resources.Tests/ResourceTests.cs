using System.Reflection;

namespace Bitwarden.Server.Sdk.Resources.Tests;

/// <summary>
/// A resource derives its <c>type</c> from its own name and marks the audit members read-only.
/// </summary>
public sealed class ResourceTests
{
    [Fact]
    public void Type_NoAttribute_IsTheRecordsNameInKebabCase()
    {
        Assert.Equal("api-key", new ApiKey().Type);
    }

    // A caller may read who changed a resource and when, but only the server sets it.
    [Theory]
    [InlineData(nameof(Resource.CreatedAt))]
    [InlineData(nameof(Resource.CreatedBy))]
    [InlineData(nameof(Resource.UpdatedAt))]
    [InlineData(nameof(Resource.UpdatedBy))]
    [InlineData(nameof(Resource.DeletedAt))]
    [InlineData(nameof(Resource.DeletedBy))]
    public void AuditMember_IsReadOnly(string member)
    {
        Assert.True(typeof(Resource).GetProperty(member)!.IsDefined(typeof(ReadOnlyAttribute)));
    }

    // The identifier and version travel in requests: a replace names both.
    [Theory]
    [InlineData(nameof(Resource.Id))]
    [InlineData(nameof(Resource.Type))]
    [InlineData(nameof(Resource.Version))]
    public void IdentityMember_IsNotReadOnly(string member)
    {
        Assert.False(typeof(Resource).GetProperty(member)!.IsDefined(typeof(ReadOnlyAttribute)));
    }

    public sealed record ApiKey : Resource;
}

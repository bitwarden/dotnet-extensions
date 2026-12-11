using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Data.Abstractions.Tests;

public sealed class RowOwnershipServiceCollectionExtensionsTests
{
    [Fact]
    public void AddRowOwnership_WithNoneRegistered_RegistersTheContextReadingOwnershipAsASingleton()
    {
        var services = new ServiceCollection();

        services.AddRowOwnership();

        var actual = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRowOwnership));
        Assert.Equal(typeof(DefaultRowOwnership), actual.ImplementationType);
        Assert.Equal(ServiceLifetime.Singleton, actual.Lifetime);
    }

    [Fact]
    public void AddRowOwnership_WithTheServicesOwnRegisteredFirst_KeepsIt()
    {
        var services = new ServiceCollection();
        services.AddScoped<IRowOwnership, OwnRowOwnership>();

        services.AddRowOwnership();

        var actual = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRowOwnership));
        Assert.Equal(typeof(OwnRowOwnership), actual.ImplementationType);
    }

    [Fact]
    public void AddRowOwnership_Twice_RegistersItOnce()
    {
        var services = new ServiceCollection();

        services.AddRowOwnership().AddRowOwnership();

        Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IRowOwnership));
    }

    [Fact]
    public void AddRowOwnership_WithNoServiceCollection_ThrowsNamingIt()
    {
        var actual = Assert.Throws<ArgumentNullException>(() => RowOwnershipServiceCollectionExtensions.AddRowOwnership(null!));

        Assert.Equal("services", actual.ParamName);
    }

    private sealed class OwnRowOwnership : IRowOwnership
    {
        public Guid RequireOrganization() => Guid.Empty;

        public Guid RequireUser() => Guid.Empty;

        public Guid RequireProvider() => Guid.Empty;

        public Guid? Organization() => null;

        public Guid? User() => null;

        public Guid? Provider() => null;
    }
}

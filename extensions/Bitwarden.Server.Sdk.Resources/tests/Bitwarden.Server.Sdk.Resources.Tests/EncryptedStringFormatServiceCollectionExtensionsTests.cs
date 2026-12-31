using Microsoft.Extensions.DependencyInjection;

namespace Bitwarden.Server.Sdk.Resources.Tests;

public sealed class EncryptedStringFormatServiceCollectionExtensionsTests
{
    [Fact]
    public void AddEncryptedStringFormat_WithNoneRegistered_RegistersTheServersCheckAsASingleton()
    {
        var services = new ServiceCollection();

        services.AddEncryptedStringFormat();

        var actual = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEncryptedStringFormat));
        Assert.Equal(typeof(EncryptedStringFormat), actual.ImplementationType);
        Assert.Equal(ServiceLifetime.Singleton, actual.Lifetime);
    }

    [Fact]
    public void AddEncryptedStringFormat_WithAnotherRegisteredFirst_KeepsIt()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IEncryptedStringFormat, AcceptsNothing>();

        services.AddEncryptedStringFormat();

        var actual = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IEncryptedStringFormat));
        Assert.Equal(typeof(AcceptsNothing), actual.ImplementationType);
    }

    [Fact]
    public void AddEncryptedStringFormat_WithNoUnsignedSharedKeyFormat_RegistersTheServersCheckAsASingleton()
    {
        var services = new ServiceCollection();

        services.AddEncryptedStringFormat();

        var actual = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IUnsignedSharedKeyFormat));
        Assert.Equal(typeof(UnsignedSharedKeyFormat), actual.ImplementationType);
        Assert.Equal(ServiceLifetime.Singleton, actual.Lifetime);
    }

    [Fact]
    public void AddEncryptedStringFormat_WithAnotherUnsignedSharedKeyFormatFirst_KeepsIt()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IUnsignedSharedKeyFormat, AcceptsNoKey>();

        services.AddEncryptedStringFormat();

        var actual = Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IUnsignedSharedKeyFormat));
        Assert.Equal(typeof(AcceptsNoKey), actual.ImplementationType);
    }

    [Fact]
    public void AddEncryptedStringFormat_WithNoServiceCollection_ThrowsNamingIt()
    {
        var actual = Assert.Throws<ArgumentNullException>(
            () => EncryptedStringFormatServiceCollectionExtensions.AddEncryptedStringFormat(null!));

        Assert.Equal("services", actual.ParamName);
    }

    private sealed class AcceptsNothing : IEncryptedStringFormat
    {
        public bool IsWellFormed(string value) => false;
    }

    private sealed class AcceptsNoKey : IUnsignedSharedKeyFormat
    {
        public bool IsWellFormed(string value) => false;
    }
}

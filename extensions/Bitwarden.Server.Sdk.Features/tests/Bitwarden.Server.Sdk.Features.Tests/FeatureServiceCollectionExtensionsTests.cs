using Bitwarden.Server.Sdk.Features;
using LaunchDarkly.Sdk;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Bitwarden.Server.Sdk.UnitTests.Features;

public class FeatureServiceCollectionExtensionsTests
{
    [Fact]
    public void AddFeatureFlagServices_Works()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Bitwarden.Server.Sdk.Features.Tests",
        });

        builder.Services.AddFeatureFlagServices();

        var host = builder.Build();

        _ = host.Services.GetRequiredService<IFeatureService>();
    }

    [Fact]
    public void AddKnownFeatureFlags_Works()
    {
        var services = new ServiceCollection();
        services.AddKnownFeatureFlags(["feature-one", "feature-two"]);

        var sp = services.BuildServiceProvider();

        var featureFlagOptions = sp.GetRequiredService<IOptions<FeatureFlagOptions>>().Value;

        Assert.Equal(["feature-one", "feature-two"], featureFlagOptions.KnownFlags);
    }

    [Fact]
    public void AddKnownFeatureFlags_MultipleTimes_AddsAll()
    {
        var services = new ServiceCollection();
        services.AddKnownFeatureFlags(["feature-one", "feature-two"]);
        services.AddKnownFeatureFlags(["feature-three"]);

        var sp = services.BuildServiceProvider();

        var featureFlagOptions = sp.GetRequiredService<IOptions<FeatureFlagOptions>>().Value;

        Assert.Equal(["feature-one", "feature-two", "feature-three"], featureFlagOptions.KnownFlags);
    }

    [Fact]
    public void AddFeatureFlagValues_Works()
    {
        var services = new ServiceCollection();
        services.AddFeatureFlagValues(
            [
                KeyValuePair.Create("feature-one", "true"),
                KeyValuePair.Create("feature-two", "false"),
            ]
        );

        var sp = services.BuildServiceProvider();

        var featureFlagOptions = sp.GetRequiredService<IOptions<FeatureFlagOptions>>().Value;

        var featureOneValue = Assert.Contains("feature-one", featureFlagOptions.FlagValues);
        Assert.Equal("true", featureOneValue);

        var featureTwoValue = Assert.Contains("feature-two", featureFlagOptions.FlagValues);
        Assert.Equal("false", featureTwoValue);
    }

    [Fact]
    public void AddFeatureFlagValues_MultipleTimes_AddMoreAndOverwritesExisting()
    {
        var services = new ServiceCollection();
        services.AddFeatureFlagValues(
            [
                KeyValuePair.Create("feature-one", "true"),
                KeyValuePair.Create("feature-two", "false"),
            ]
        );

        services.AddFeatureFlagValues(
            [
                KeyValuePair.Create("feature-one", "value"), // Override existing value
                KeyValuePair.Create("feature-three", "1"),
            ]
        );

        var sp = services.BuildServiceProvider();

        var featureFlagOptions = sp.GetRequiredService<IOptions<FeatureFlagOptions>>().Value;

        var featureOneValue = Assert.Contains("feature-one", featureFlagOptions.FlagValues);
        Assert.Equal("value", featureOneValue);

        var featureTwoValue = Assert.Contains("feature-two", featureFlagOptions.FlagValues);
        Assert.Equal("false", featureTwoValue);

        var featureThreeValue = Assert.Contains("feature-three", featureFlagOptions.FlagValues);
        Assert.Equal("1", featureThreeValue);
    }

    [Fact]
    public void AddContextBuilder_Works()
    {
        var services = new ServiceCollection();
        services.AddContextBuilder<TestContextBuilder>();
        var sp = services.BuildServiceProvider();

        var contextBuilder = sp.GetRequiredService<IContextBuilder>();

        var context = contextBuilder.Build();

        Assert.Equal("User", context.Kind.Value);
        Assert.Equal("test-user", context.Key);
    }

    [Fact(Explicit = true)]
    public void UsingSdkKey_Works()
    {
        const string SdkKeyEnv = "LAUNCH_DARKLY_SDK_KEY";

        // Set a feature flag key that is known to be true at the current time,
        // you can then also put a flag that is known to be false and expect that the
        // test will fail.
        const string TrueFlag = "TRUE_FEATURE_FLAG";

        var sdkKey = System.Environment.GetEnvironmentVariable(SdkKeyEnv);

        if (string.IsNullOrEmpty(sdkKey))
        {
            Assert.Skip($"{SdkKeyEnv} not set.");
        }

        var trueFlagKey = System.Environment.GetEnvironmentVariable(TrueFlag);

        if (string.IsNullOrEmpty(trueFlagKey))
        {
            Assert.Skip($"{TrueFlag} not set.");
        }

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Bitwarden.Server.Sdk.Features.Tests",
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            { "Features:LaunchDarkly:SdkKey", sdkKey },
        });

        builder.Services.AddFeatureFlagServices();

        using var app = builder.Build();
        var featureService = app.Services.GetRequiredService<IFeatureService>();

        Assert.True(featureService.IsEnabled(trueFlagKey));
    }

    [Fact]
    public void GetAllClientFlags_WithoutSdkKey_ReturnsEveryFlagValue()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Bitwarden.Server.Sdk.Features.Tests",
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            { "Features:FlagValues:bool-flag", "true" },
            { "Features:FlagValues:int-flag", "2" },
            { "Features:FlagValues:string-flag", "test-value" },
        });

        builder.Services.AddFeatureFlagServices();

        using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var featureService = scope.ServiceProvider.GetRequiredService<IFeatureService>();

        var clientFlags = featureService.GetAllClientFlags();

        Assert.Equal(3, clientFlags.Count);
        Assert.True(Assert.Contains("bool-flag", clientFlags).GetValue<bool>());
        Assert.Equal(2, Assert.Contains("int-flag", clientFlags).GetValue<int>());
        Assert.Equal("test-value", Assert.Contains("string-flag", clientFlags).GetValue<string>());
    }

    [Fact(Explicit = true)]
    public void GetAllClientFlags_UsingSdkKey_ReturnsOnlyClientSideFlags()
    {
        const string SdkKeyEnv = "LAUNCH_DARKLY_SDK_KEY";

        // A flag with "SDKs using client-side ID" selected in LaunchDarkly, and a flag without it.
        const string ClientSideFlag = "CLIENT_SIDE_FEATURE_FLAG";
        const string ServerSideFlag = "SERVER_SIDE_FEATURE_FLAG";

        var sdkKey = System.Environment.GetEnvironmentVariable(SdkKeyEnv);

        if (string.IsNullOrEmpty(sdkKey))
        {
            Assert.Skip($"{SdkKeyEnv} not set.");
        }

        var clientSideFlagKey = System.Environment.GetEnvironmentVariable(ClientSideFlag);
        var serverSideFlagKey = System.Environment.GetEnvironmentVariable(ServerSideFlag);

        if (string.IsNullOrEmpty(clientSideFlagKey) || string.IsNullOrEmpty(serverSideFlagKey))
        {
            Assert.Skip($"{ClientSideFlag} and {ServerSideFlag} must both be set.");
        }

        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ApplicationName = "Bitwarden.Server.Sdk.Features.Tests",
        });

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            { "Features:LaunchDarkly:SdkKey", sdkKey },
        });

        builder.Services.AddFeatureFlagServices();

        using var app = builder.Build();
        using var scope = app.Services.CreateScope();
        var featureService = scope.ServiceProvider.GetRequiredService<IFeatureService>();

        var clientFlags = featureService.GetAllClientFlags();

        Assert.Contains(clientSideFlagKey, clientFlags);
        Assert.DoesNotContain(serverSideFlagKey, clientFlags);
    }

    private class TestContextBuilder : IContextBuilder
    {
        public Context Build()
        {
            return Context.New(ContextKind.Of("User"), "test-user");
        }
    }
}

using Bitwarden.Server.Sdk.Features;
using LaunchDarkly.Sdk;
using LaunchDarkly.Sdk.Server;
using LaunchDarkly.Sdk.Server.Interfaces;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Bitwarden.Server.Sdk.UnitTests.Features;

public class LaunchDarklyFeatureServiceTests
{
    private class FakeLaunchDarklyClientProvider(ILdClient client) : ILaunchDarklyClientProvider
    {
        public int GetCalls { get; private set; }

        public ILdClient Get()
        {
            GetCalls++;
            return client;
        }
    }

    private readonly ILdClient _ldClient;
    private readonly IContextBuilder _contextBuilder;
    private readonly IOptionsMonitor<FeatureFlagOptions> _featureFlagOptions;
    private readonly FakeLaunchDarklyClientProvider _clientProvider;

    private readonly LaunchDarklyFeatureService _sut;

    public LaunchDarklyFeatureServiceTests()
    {
        _ldClient = Substitute.For<ILdClient>();
        _contextBuilder = Substitute.For<IContextBuilder>();
        _featureFlagOptions = Substitute.For<IOptionsMonitor<FeatureFlagOptions>>();
        _clientProvider = new FakeLaunchDarklyClientProvider(_ldClient);

        _sut = new LaunchDarklyFeatureService(
            _clientProvider,
            _contextBuilder,
            _featureFlagOptions,
            NullLogger<LaunchDarklyFeatureService>.Instance
        );
    }

    [Fact]
    public void Constructor_DoesNotGetClient()
    {
        Assert.Equal(0, _clientProvider.GetCalls);
    }

    [Fact]
    public void Evaluations_GetClientOnce()
    {
        _ = _sut.IsEnabled("feature-one");
        _ = _sut.GetIntVariation("feature-two");
        _ = _sut.GetStringVariation("feature-three");

        Assert.Equal(1, _clientProvider.GetCalls);
    }

    [Fact]
    public void GetAll()
    {
        var flagsState = FeatureFlagsState.Builder()
            .AddFlag("feature-one", new EvaluationDetail<LdValue>(LdValue.Of(true), 0, default))
            .AddFlag("feature-two", new EvaluationDetail<LdValue>(LdValue.Of(1), 1, default))
            .AddFlag("feature-three", new EvaluationDetail<LdValue>(LdValue.Of("test-value"), 2, default))
            .Build();

        _ldClient.AllFlagsState(Arg.Any<Context>())
            .Returns(flagsState);

        _featureFlagOptions.CurrentValue.Returns(new FeatureFlagOptions
        {
            KnownFlags = ["feature-one", "feature-two", "feature-three"],
        });

        var allFlags = _sut.GetAll();

        Assert.Equal(3, allFlags.Count);

        var featureOneValue = Assert.Contains("feature-one", allFlags);
        Assert.True(featureOneValue.GetValue<bool>());

        var featureTwoValue = Assert.Contains("feature-two", allFlags);
        Assert.Equal(1, featureTwoValue.GetValue<int>());

        var featureThreeValue = Assert.Contains("feature-three", allFlags);
        Assert.Equal("test-value", featureThreeValue.GetValue<string>());
    }

    [Fact]
    public void GetAll_OnlyReturnsKnownFlags()
    {
        var flagsState = FeatureFlagsState.Builder()
            .AddFlag("feature-one", new EvaluationDetail<LdValue>(LdValue.Of(true), 0, default))
            .AddFlag("feature-two", new EvaluationDetail<LdValue>(LdValue.Of(true), 1, default))
            .Build();

        _ldClient.AllFlagsState(Arg.Any<Context>())
            .Returns(flagsState);

        _featureFlagOptions.CurrentValue.Returns(new FeatureFlagOptions
        {
            KnownFlags = ["feature-one"],
        });

        var allFlags = _sut.GetAll();

        Assert.Single(allFlags);
        var flagValue = Assert.Contains("feature-one", allFlags);
        Assert.True(flagValue.GetValue<bool>());
    }

    [Fact]
    public void GetAllClientFlags_WithSdkKey_ReturnsClientSideFlags()
    {
        var flagsState = FeatureFlagsState.Builder()
            .AddFlag("feature-one", new EvaluationDetail<LdValue>(LdValue.Of(true), 0, default))
            .AddFlag("feature-two", new EvaluationDetail<LdValue>(LdValue.Of(1), 1, default))
            .AddFlag("feature-three", new EvaluationDetail<LdValue>(LdValue.Of("test-value"), 2, default))
            .Build();

        _ldClient
            .AllFlagsState(
                Arg.Any<Context>(),
                Arg.Is<FlagsStateOption[]>(options => options.SequenceEqual(new[] { FlagsStateOption.ClientSideOnly })))
            .Returns(flagsState);

        _featureFlagOptions.CurrentValue.Returns(new FeatureFlagOptions
        {
            LaunchDarkly = { SdkKey = "sdk-key" },
        });

        var clientFlags = _sut.GetAllClientFlags();

        Assert.Equal(3, clientFlags.Count);

        var featureOneValue = Assert.Contains("feature-one", clientFlags);
        Assert.True(featureOneValue.GetValue<bool>());

        var featureTwoValue = Assert.Contains("feature-two", clientFlags);
        Assert.Equal(1, featureTwoValue.GetValue<int>());

        var featureThreeValue = Assert.Contains("feature-three", clientFlags);
        Assert.Equal("test-value", featureThreeValue.GetValue<string>());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void GetAllClientFlags_WithoutSdkKey_ReturnsEveryFlag(string? sdkKey)
    {
        var flagsState = FeatureFlagsState.Builder()
            .AddFlag("feature-one", new EvaluationDetail<LdValue>(LdValue.Of(true), 0, default))
            .AddFlag("feature-two", new EvaluationDetail<LdValue>(LdValue.Of(false), 1, default))
            .Build();

        _ldClient
            .AllFlagsState(Arg.Any<Context>(), Arg.Is<FlagsStateOption[]>(options => options.Length == 0))
            .Returns(flagsState);

        _featureFlagOptions.CurrentValue.Returns(new FeatureFlagOptions
        {
            LaunchDarkly = { SdkKey = sdkKey },
        });

        var clientFlags = _sut.GetAllClientFlags();

        Assert.Equal(2, clientFlags.Count);
        Assert.True(Assert.Contains("feature-one", clientFlags).GetValue<bool>());
        Assert.False(Assert.Contains("feature-two", clientFlags).GetValue<bool>());
    }

    [Fact]
    public void GetAllClientFlags_DoesNotUseKnownFlags()
    {
        var flagsState = FeatureFlagsState.Builder()
            .AddFlag("feature-one", new EvaluationDetail<LdValue>(LdValue.Of(true), 0, default))
            .Build();

        _ldClient.AllFlagsState(Arg.Any<Context>(), Arg.Any<FlagsStateOption[]>())
            .Returns(flagsState);

        _featureFlagOptions.CurrentValue.Returns(new FeatureFlagOptions
        {
            KnownFlags = ["feature-two"],
            LaunchDarkly = { SdkKey = "sdk-key" },
        });

        var clientFlags = _sut.GetAllClientFlags();

        var flagValue = Assert.Single(clientFlags);
        Assert.Equal("feature-one", flagValue.Key);
    }

    [Fact]
    public void GetAllClientFlags_SkipsUnsupportedValueTypes()
    {
        var flagsState = FeatureFlagsState.Builder()
            .AddFlag("bool-flag", new EvaluationDetail<LdValue>(LdValue.Of(true), 0, default))
            .AddFlag("null-flag", new EvaluationDetail<LdValue>(LdValue.Null, 0, default))
            .AddFlag("array-flag", new EvaluationDetail<LdValue>(LdValue.ArrayOf(LdValue.Of(1)), 0, default))
            .AddFlag("object-flag", new EvaluationDetail<LdValue>(LdValue.BuildObject().Add("key", "value").Build(), 0, default))
            .Build();

        _ldClient.AllFlagsState(Arg.Any<Context>(), Arg.Any<FlagsStateOption[]>())
            .Returns(flagsState);

        _featureFlagOptions.CurrentValue.Returns(new FeatureFlagOptions
        {
            LaunchDarkly = { SdkKey = "sdk-key" },
        });

        var clientFlags = _sut.GetAllClientFlags();

        var flagValue = Assert.Single(clientFlags);
        Assert.Equal("bool-flag", flagValue.Key);
    }

    [Fact]
    public void GetAllClientFlags_InvalidFlagsState_ReturnsEmpty()
    {
        var flagsState = FeatureFlagsState.Builder()
            .Valid(false)
            .AddFlag("feature-one", new EvaluationDetail<LdValue>(LdValue.Of(true), 0, default))
            .Build();

        _ldClient.AllFlagsState(Arg.Any<Context>(), Arg.Any<FlagsStateOption[]>())
            .Returns(flagsState);

        _featureFlagOptions.CurrentValue.Returns(new FeatureFlagOptions
        {
            LaunchDarkly = { SdkKey = "sdk-key" },
        });

        Assert.Empty(_sut.GetAllClientFlags());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IsEnabled_PassesAlongDetails(bool defaultValue)
    {
        _ldClient
            .BoolVariation("feature-one", Arg.Any<Context>(), defaultValue)
            .Returns(true);

        Assert.True(_sut.IsEnabled("feature-one", defaultValue));
    }

    [Fact]
    public void IsEnabled_MultipleCalls_BuildsContextEachTime()
    {
        _ = _sut.IsEnabled("feature-one");
        _ = _sut.IsEnabled("feature-one");

        // Caching the context is the responsibility of the IContextBuilder implementation
        _contextBuilder.Received(2).Build();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(int.MaxValue)]
    public void GetIntVariation_PassesAlongDetails(int defaultValue)
    {
        _ldClient
            .IntVariation("feature-one", Arg.Any<Context>(), defaultValue)
            .Returns(1);

        Assert.Equal(1, _sut.GetIntVariation("feature-one", defaultValue));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("test")]
    public void GetStringVariation_PassesAlongDetails(string? defaultValue)
    {
        _ldClient
            .StringVariation("feature-one", Arg.Any<Context>(), defaultValue)
            .Returns("my-value");

        Assert.Equal("my-value", _sut.GetStringVariation("feature-one", defaultValue));
    }
}

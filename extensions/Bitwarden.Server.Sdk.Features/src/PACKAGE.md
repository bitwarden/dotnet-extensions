# Bitwarden.Server.Sdk.Features

## About

This package enables the use of feature flags to allow remotely toggling features. You can read more about
feature management at Bitwarden by reading
[this ADR](https://contributing.bitwarden.com/architecture/adr/feature-management).

## How to use

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.Services.AddFeatureFlagServices();

var app = builder.Build();

app.UseRouting();

app.UseFeatureFlagChecks();

app.MapGet("/", () =>
{
    return Results.Ok("my-feature enabled!");
})
    .RequireFeature("my-feature");

app.Run();
```

```csharp
class MyService(IFeatureService featureService)
{
    public void Run()
    {
        if (featureService.IsEnabled("my-feature"))
        {
            RunNew();
        }
        else
        {
            RunOld();
        }
    }
}
```

The `[RequireFeature]` attribute can also be placed on a controller class or individual controller
actions.

Both the `RequireFeature` method on minimal API endpoints and the `[RequireFeature]` attribute
require the `UseFeatureFlagChecks()` middleware to be registered. It needs to be after `UseRouting`
and before `UseEndpoints`/`Map*`. If you rely on authentication information in your custom
[context builder](#context-builder) then the middleware should also be registered after your
authentication middleware.

Out of the box, this package binds our options object `FeatureFlagOptions` to the `Features` section
of configuration. This means to enable the use of Launch Darkly you need to have
`Features:LaunchDarkly:SdkKey` set. If no key is set then local flag values can be used through
`Features:FlagValues:<Key>=<Value>`. This can be helpful for local development.

`Features:KnownFlags` must be populated with all flag keys that you wish to be returned from
`IFeatureService.GetAll()`. If you have no need to use that method you do not need to add values to
that option. `IFeatureService.IsEnabled` and other single feature checks work without it, and so
does `IFeatureService.GetAllClientFlags()`.

Example JSON configuration:

```json
{
  "Features": {
    "FlagValues": {
      "my-flag": true,
      "another-flag": false
    },
    "KnownFlags": ["my-flag"],
    "LaunchDarkly": {
      "SdkKey": "your-sdk-key"
    }
  }
}
```

## Connect to LaunchDarkly

The package connects to LaunchDarkly the first time the service evaluates a flag, not when
`IFeatureService` is resolved. A service that injects `IFeatureService` but never evaluates a flag
doesn't connect, so it uses no LaunchDarkly service connection. The first evaluation waits for the
connection, up to LaunchDarkly's start wait time of 10 seconds by default. Until LaunchDarkly
responds, flags return their default values.

The package logs the connection's status under the
`Bitwarden.Server.Sdk.Features.LaunchDarklyClientProvider` category, so you can alert on these
events:

| Event ID | Level | Meaning |
|----------|-------|---------|
| 5 | Warning | The connection is interrupted. Flags use their last known values, or their defaults if none were received, until it reconnects. |
| 6 | Error | The connection is off and won't reconnect, for example because the SDK key is invalid. Flags return their default values. |
| 7 | Information | The connection is working. |
| 8 | Warning | LaunchDarkly hasn't connected yet, either when the client started or on each failed attempt before the first connection. The message includes the last error. Flags return their default values until it connects. |

## Get the flags clients need

`IFeatureService.GetAllClientFlags()` returns every flag that LaunchDarkly makes available to
client-side SDKs, with its value for the current context. Use it to send flag values to clients
without listing the flag keys in this service.

- A flag is returned when **SDKs using client-side ID** is selected under its client-side SDK
  availability in LaunchDarkly. Selecting only **SDKs using Mobile key** does not return it.
- When `Features:LaunchDarkly:SdkKey` is not set, every flag in `Features:FlagValues` is returned.
- Only boolean, integer and string flags are returned. Other values are left out.

```csharp
app.MapGet("/config", (IFeatureService featureService) =>
{
    return Results.Ok(featureService.GetAllClientFlags());
});
```

## Flag Key Collections

Instead of passing raw string literals to `IsEnabled`, `RequireFeature`, or `[RequireFeature]`,
define your flags as constants in a `partial` class and annotate it with `[FlagKeyCollection]`:

```csharp
[FlagKeyCollection]
public static partial class FeatureFlags
{
    public const string MyNewFeature = "my-new-feature";
    public const string AnotherFlag  = "another-flag";
}
```

The `Bitwarden.Server.Sdk.Features.Analyzers` NuGet package (which ships alongside this package)
includes a source generator that automatically adds a `GetKeys()` method to the class. Pass it to
`AddKnownFeatureFlags()` so the runtime can validate and pre-load flag values at startup:

```csharp
builder.Services.AddFeatureFlagServices();
builder.Services.AddKnownFeatureFlags(FeatureFlags.GetKeys());
```

### Diagnostics

The analyzer package also includes two Roslyn diagnostics for classes annotated with
`[FlagKeyCollection]`:

| ID | Severity |
|----|----------|
| [BW0001](https://github.com/bitwarden/dotnet-extensions/blob/main/docs/diagnostics.md#bw0001) | Info |
| [BW0002](https://github.com/bitwarden/dotnet-extensions/blob/main/docs/diagnostics.md#bw0002) | Warning |

## Customization

### Context Builder

By default the feature flag context will be for an anonymous user. This doesn't allow granular
targeting of feature flag values. To enable this you can implement your own `IContextBuilder` and
register it using `services.AddContextBuilder<MyContextBuilder>()`. Learn more about context
configuration by reading the code docs on `IContextBuilder` and reading Launch Darkly's docs on
[context configuration](https://launchdarkly.com/docs/sdk/features/context-config#expand-net-server-side-code-sample).

### OnFeatureCheckFailed

The response that is sent back to the client on failed feature checks will return a problem details
formatted error with a 404 status code by default but this can be customized through the
`OnFeatureCheckFailed` property on `FeatureCheckOptions`.

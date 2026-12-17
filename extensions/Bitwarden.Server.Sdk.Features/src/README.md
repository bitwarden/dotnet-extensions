# Server SDK Feature Flags

Feature flag system with LaunchDarkly integration.

- `IFeatureService` - Service for getting feature flag values
- `LaunchDarklyFeatureService` - LaunchDarkly implementation
- `RequireFeatureAttribute` - Controller/action attribute for requiring features
- `FeatureEndpointConventionBuilderExtensions` - `.RequireFeature()` for minimal APIs
- `FeatureCheckMiddleware` - Middleware for feature checks
- `FeatureServiceCollectionExtensions` - DI extensions: `AddKnownFeatureFlags()`, `AddFeatureFlagValues()`
- `FeatureApplicationBuilderExtensions` - `.UseFeatureFlagChecks()` middleware
- `IContextBuilder` - Extension point for consumers to customize the context that is used when evaluating feature flag values
- `FeatureCheckOptions` - Options object used for customizing the behavior of feature checks

## Connecting to LaunchDarkly lazily

LaunchDarkly bills every connected client, and a service can resolve `IFeatureService` without evaluating a flag, for
example through middleware that runs on every request. So nothing connects until a flag is evaluated:
`LaunchDarklyClientProvider` creates the client on its first `Get()`, `LaunchDarklyFeatureService` calls `Get()` on its
first evaluation, and `FeatureCheckMiddleware` resolves `IFeatureService` only for endpoints that check a feature. Keep
new code on that path from resolving the client early.

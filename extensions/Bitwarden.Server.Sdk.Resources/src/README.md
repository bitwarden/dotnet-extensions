# Bitwarden.Server.Sdk.Resources

**Audience:** engineers changing this package.

What a Bitwarden service's API looks like to its callers. See [PACKAGE.md](PACKAGE.md) for using it.

## What belongs here

Anything that shapes what a caller sends or receives. Error types a service and its callers both need belong in
Bitwarden.Server.Sdk.Errors.

## How it works

- **The envelope.** A resource is a flat record. `ResourceEnvelope` moves its members into and out of the `attributes`
  object the API standards require, and `ResourceTypes` derives its `type` from the record's name.
- **Errors take two paths.** `ErrorResponseExceptionHandler` answers an exception, and `StatusCodeErrorWriter` answers a
  failure status set without a body, such as routing's `404`. A status given a code of its own in one usually
  needs it in the other.
- **One reader for filters.** `FilterSyntax` splits both lists and ranges, so an escaped comma means the same in either.
- **One name for an enumeration member.** `EnumValues` holds the published name of each member, for whatever writes,
  reads or validates one.

## Known limitations

- Nothing enforces `[ReadOnly]`, `[SelfHostedOnly]` or `[NotSelfHostedOnly]` (`ReadOnlyAttribute.cs`,
  `SelfHostedOnlyAttribute.cs`, `NotSelfHostedOnlyAttribute.cs`): they only mark a member or an operation.
- `InvalidRequestException` always has the title "A field has an invalid value." whatever its code
  (`ErrorResponseExceptionHandler.cs`).
- The error document is written with the host's `JsonOptions` (`StatusCodeErrorWriter.cs`,
  `ErrorResponseExceptionHandler.cs`), so by default it carries `null` members such as `"id": null`.

## Testing

The tests are in `tests/Bitwarden.Server.Sdk.Resources.Tests`, in folders that mirror `src`.

```bash
dotnet test --project extensions/Bitwarden.Server.Sdk.Resources/tests/Bitwarden.Server.Sdk.Resources.Tests
```

# Bitwarden.Server.Sdk.Resources

**Audience:** engineers changing this package.

What a Bitwarden service's API looks like to its callers. See [PACKAGE.md](PACKAGE.md) for using it.

## What belongs here

Anything that shapes what a caller sends or receives. Error types a service and its callers both need belong in
Bitwarden.Server.Sdk.Errors.

## How it works

- **The envelope.** A resource is a flat record. `ResourceEnvelope` moves its members into and out of the `attributes`
  object the API standards require, and `ResourceTypes` derives its `type` from the record's name.
- **Errors take three paths.** `RequestRefusal` answers a request whose values or body are refused before the handler
  runs, `ErrorResponseExceptionHandler` answers an exception, and `StatusCodeErrorWriter` answers a failure status set
  without a body, such as routing's `404`. A status given a code of its own in one of the last two usually needs it in
  the other.
- **One reader for filters.** `FilterSyntax` splits both lists and ranges, so an escaped comma means the same in either.
- **One name for an enumeration member.** `EnumValues` holds the published name of each member, for whatever writes,
  reads or validates one.

## Known limitations

- Nothing enforces `[SelfHostedOnly]` or `[NotSelfHostedOnly]` (`SelfHostedOnlyAttribute.cs`,
  `NotSelfHostedOnlyAttribute.cs`): they only mark an operation.
- `InvalidRequestException` always has the title "A field has an invalid value." whatever its code
  (`ErrorResponseExceptionHandler.cs`).
- The error document is written with the host's `JsonOptions` (`StatusCodeErrorWriter.cs`,
  `ErrorResponseExceptionHandler.cs`, `Endpoints/RequestRefusal.cs`), so by default it carries `null` members such as `"id": null`.
- A cursor a caller writes by hand can hold a value of the right type that the column cannot take, such as a date
  without `Z` for a PostgreSQL `timestamp with time zone`. The query then fails with a `500`
  (`Querying/CursorQueryable.cs`). A cursor the operation issued never does.
- A list paged by cursor stops at a row whose sort field holds a null character: `ToCursorPage` issues a cursor that
  `Page` refuses (`Querying/CursorQueryable.cs`). A resource document cannot store one, but a row written another way
  can hold one.
- The charset a resource document declares is ignored (`ResourceDocumentReading.cs`): the body is read as UTF-8 unless it
  starts with another encoding's byte order mark, so text in any other encoding is read wrongly.
- A form model's renamed collection is filled only when its type is an array, a `List<T>` or an interface that `List<T>`
  implements, it has a public setter, and its values are sent under the bare name (`Endpoints/RequestRefusal.cs`).
  Another, such as a `HashSet<T>` or one sent as `ids[0]=5`, is left unset with no error, where MVC fills it.
- A `byte[]` member of a form model is read as a list of numbers, where MVC reads it as base64
  (`Endpoints/RequestRefusal.cs`).

## Testing

The tests are in `tests/Bitwarden.Server.Sdk.Resources.Tests`, in folders that mirror `src`.

```bash
dotnet test --project extensions/Bitwarden.Server.Sdk.Resources/tests/Bitwarden.Server.Sdk.Resources.Tests
```

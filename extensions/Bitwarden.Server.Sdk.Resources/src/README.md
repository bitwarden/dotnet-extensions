# Bitwarden.Server.Sdk.Resources

**Audience:** engineers changing this package.

This package defines what a Bitwarden service's API looks like to its callers: resource documents, standard operations,
the error document, querying, bulk operations and their OpenAPI description. See [PACKAGE.md](PACKAGE.md) for how to
use it.

## What belongs here

Anything that shapes what a caller sends, receives or reads in the OpenAPI document. Hosting, authentication,
telemetry, the serializer settings and the general OpenAPI setup belong in Bitwarden.Server.Sdk.Service; error types a
service and its callers both need belong in Bitwarden.Server.Sdk.Errors.

- **Entry points stay few and explicit.** Bitwarden.Server.Sdk.Service calls `AddStandardErrors`,
  `AddStandardEndpoints`, `AddEncryptedStringFormat`, `UseStandardStatusCodePages`, `RequireStandards` and
  `DescribeResources` for every service. A service calls `WithStandards` on its own groups. A new behavior hangs off
  one of these rather than asking each service for another call.
- **Other packages extend the standard endpoints** through `IStandardEndpointCheck` (more startup checks),
  `IStandardEndpointFilterProvider` (more filters) and `IExceptionTranslator` (a library's exceptions).
- **Zero knowledge.** The package never decrypts or logs an encrypted value. `[Encrypted]` checks the value's length,
  and its shape when `WellFormed` is set. No test fixture holds plaintext Vault Data.
- **The shape check stays behind `IEncryptedStringFormat`.** `EncryptedStringFormat`, the default, is a port of the
  Bitwarden server's `EncryptedStringAttribute`. The class is internal because Key Management owns the format and may
  register its own check in its place.

## How it works

A standard endpoint is meant to behave as the same operation written as an MVC controller action would: the same
binding, validation, refusal wording and OpenAPI description. `WithStandards()` adds two things to each endpoint a
group maps. `StandardEndpointConvention` adds the metadata, the documented success status, the authorization and the
body check. `StandardEndpointFilter` does what model binding, validation and action filters do around a controller
action.

- **The envelope.** A resource is a flat record. `ResourceEnvelope` moves its members into and out of the `attributes`
  object the API standards require, and `ResourceTypes` derives its `type` from the record's name.
  `ResourceDocumentJsonConverterFactory` does this by reflection, so the package isn't AOT-safe.
- **Errors take three paths.** `RequestRefusal` answers a value or body that fails binding or validation.
  `ErrorResponseExceptionHandler` answers an exception, including those the query types and bulk checks throw before
  the handler runs. `StatusCodeErrorWriter` answers a failure status set without a body, such as routing's `404`. A
  status that gets its own error code in either of the last two usually needs the same code in the other.
- **Authorization runs before the body is read.** `RequestBodyCheck` runs a handler's `IAuthorizesOperation` attributes
  first, so a caller who may not use an operation learns nothing from its body checks. It then reads a plain JSON body
  before the framework does, to refuse it in MVC's words.
- **One reader for filters.** `FilterSyntax` splits both lists and ranges, so an escaped comma means the same in
  either.
- **One published name for an enumeration member.** `EnumValues` holds it for resource attributes, filters, search
  expressions and the OpenAPI document.
- **A declaration is checked at startup where it can be,** through `RequireStandards()`, rather than on the first
  request.
- **A page's maximum travels with its size.** `[MaximumPageSize]` is read when `PageSize` binds and carried in
  `PageSize.Maximum`. The page built from it uses that maximum to bound its size and the farthest page number, so
  `Skip` can't overflow.
- **Only the standard filter runs validation attributes.** `WithStandards()` turns off the framework's validation
  filter (`DisableValidation()`), which a host calling `AddValidation()` would otherwise run first, in the framework's
  words and regardless of `[AcceptsInvalidRequests]`.
- **Schemas are changed at the document stage.** The framework shares one schema between every member of a type, so a
  schema transformer only marks a schema with an `x-bitwarden-` extension. The document transformers read and remove
  the marks, then change the schema where it is used.

## Known limitations

Where the package falls short of the [API standards](https://contributing.bitwarden.com/architecture/server/apis) or
would surprise a service author. A fix removes its entry.

**Requests the standards refuse and the package accepts**

- Undeclared query parameters (`filter[x]`, `sort`, `fields`, `page[...]`, and the wrong paging style) are ignored, not
  refused `422`: nothing checks query keys (`Querying/FilterBinding.cs` reads only the declared key).
- An update's body `id` is never compared with the path's, and a create's reaches the handler
  (`ResourceDocumentBinding.cs`, `ValidateResource`).
- `version` is optional where optimistic concurrency applies: `Resource.Version` is `string?`, the OpenAPI document
  shows it optional, and `Concurrency.Require` skips the check when it is null. A blank `version` in a resource
  document is read as null (`Resource.cs`, `Querying/Concurrency.cs`, `ResourceDocumentBinding.cs`).
- A bulk update doesn't check the fields in `update`: read-only fields, `version`, unknown names and values of the
  wrong type all reach the handler as raw `JsonElement` (`Querying/BulkUpdate.cs`).
- A bulk replace doesn't check that each item carries an `id` or that none repeats (`Querying/BulkReplace.cs`).
- `BulkRequests.RequireDistinct` runs only when a handler calls it, and always points at `/ids/{n}`
  (`Querying/BulkRequests.cs`).
- Trimming, dropping empty strings and the 255-character default apply only to a resource's top-level attributes.
  Nested objects and plain bodies keep `""` and padding, and the implied required check accepts `""` there
  (`ResourceDocumentBinding.cs`, `Endpoints/ModelValidation.cs`).
- Two resources may share a `type`, and `[ResourceType]` values aren't validated (`ResourceTypes.cs`).

**Requests handled differently from a controller, or by the framework's two endpoint builders**

The request delegate generator builds an endpoint at compile time, and `RequestDelegateFactory` builds one at run time.

- A required header parameter that isn't a `string`, such as `[FromHeader] int`, is refused `400` whatever is sent
  where the generator builds the endpoint. The fault is in ASP.NET Core's generated code. Declare the parameter
  nullable.
- A whitespace value for a nullable value type (`int?`, or an element of an `int?[]`) is refused `422`, where a
  controller binds none (`Endpoints/RequestRefusal.cs`). An empty value binds none, except that an `int?` is refused
  `400` with an error that names no field where the runtime factory builds the endpoint.
- A query value sent more than once for a single value that isn't a `string` is refused `400` with an error that names
  no field, where a controller binds the first.
- A blank query or header value reaches a `string` member of an `[AsParameters]` model as sent, where a controller
  binds a blank query value as none (`Endpoints/BlankValues.cs` handles parameters only).
- An `[AcceptsInvalidRequests]` handler receives a required `string` sent blank as sent, where a controller binds none
  (`Endpoints/BlankValues.cs`). A required value that wasn't sent, and an empty header where the generator builds the
  endpoint, never reach the handler: both are refused `400` with an error that names no field.
- An array that wasn't sent reaches the handler empty, where a controller passes its default.
- A search refuses `?atomic=false` instead of ignoring it, because `Endpoints/BulkChecks.cs` treats a search as an
  all-or-nothing bulk operation.

**Shapes that differ from the standards**

- The audit fields are `createdAt`, `updatedAt` and `deletedAt`, not `creationDate`, `revisionDate` and `deletedDate`
  (`Resource.cs`). Changing them changes every service's wire format.
- `ReadManyResponse` takes a `Fields<T>` only for a list paged by number, not for a cursor-paged or unpaged one
  (`Endpoints/StandardResponses.cs`).
- A response narrowed by `fields` leaves out attributes its schema requires, so a generated client that enforces
  `required` can refuse it (`OpenApi/FieldsDocumentTransformer.cs`).
- A bulk action with a body per resource pairs `data` with `ids` by position, where the standards use `data` items of
  `{id, body}`. Such items are refused when `ids` is missing. When `ids` is there, `id` and `body` are ignored as
  unknown members, so the handler can receive empty bodies (`Endpoints/BulkChecks.cs`,
  `Querying/BulkInputJsonConverter.cs`).
- `BulkRefusedException` always answers `422`, never `409` when every failure is a version conflict
  (`Querying/BulkRefusedException.cs`).
- A best-effort bulk create can't return `data` with `errors` (`BulkCreatedDocument.cs`), and updates and replaces have
  no type carrying `data` with the counts.
- Malformed JSON in a plain body answers `422`, not `400`, with the serializer's own message
  (`Endpoints/RequestBodyCheck.cs`). The message for a value of the wrong type or a missing required member names .NET
  types, and a missing required member is reported at `/data`.
- A failing header is reported as `source.pointer` `/{header}`, and a missing required filter at `/data`
  (`Endpoints/RequestRefusal.cs`).
- A member renamed with `[JsonPropertyName]` is reported by its C# name in validation errors
  (`Endpoints/ModelValidation.cs`).
- Resource documents are validated a level at a time, so not every error is reported at once
  (`ResourceDocumentBinding.cs`).
- `InvalidRequestException` always has the title "A field has an invalid value." whatever its code
  (`ErrorResponseExceptionHandler.cs`).
- Route, query and header parameters bind an enumeration by its C# member name or its number, and refuse the upper
  snake case name the OpenAPI document publishes for them (`Endpoints/RequestParameters.cs`).
- Plain JSON bodies accept an enumeration's upper snake case name, its C# name in any case, and any integer, defined or
  not.
- An enumeration value of more than one word sent in another case on a resource attribute, such as `in_progress` for
  `IN_PROGRESS`, is refused `invalid-value` without the permitted values: binding accepts the name ignoring case
  (`ResourceDocumentBinding.cs`), then the serializer can't read it (`ResourceDocumentReading.cs`).

**Features the standards describe that the package doesn't provide**

- Deprecation: no `deprecated` flag and no `Deprecation`, `Sunset` or `Link` headers.
- Partial updates: no `PATCH` attribute, and `ResourceDocument<T>` can't tell an explicit `null` from an absent member.
- Asynchronous work: no job resource, `Prefer: respond-async` or `Preference-Applied`, and nothing produces a `202`.
- Content negotiation: `Accept` is ignored and `406` never produced.
- Generated documentation: no example JSON, and a search's `[Filterable]` fields aren't listed.

**Startup checks that miss a mistake**

- Operations without a standard attribute get no operation identifier, and the service still starts
  (`Endpoints/StandardEndpointConvention.cs`).
- An attribute with an empty template, the default for `[StandardCreate]` and `[StandardReadMany]`, matches any route
  (`Endpoints/StandardEndpointCheck.cs`, `Matches`).
- Nothing enforces `api/v{n}/`, lowercase or kebab case on a service's own routes.
- Mistakes in `[Sortable]` and `[Filterable]` declarations, such as a missing or repeated default sort, a field
  declared twice or a bad `MappedTo`, throw on first use, not at startup (`Querying/SortableFields.cs`,
  `Querying/StoredFields.cs`). A sort mistake also makes the whole OpenAPI document fail.

**Other surprises**

- `[Encrypted(WellFormed = true)]` accepts RSA-encrypted keys (types 3 to 6) and COSE_Encrypt values without a type
  header, which the Bitwarden server's `EncryptedStringAttribute` now refuses (`EncryptedStringFormat.cs`).
- Resource binding trims an `[Encrypted]` attribute, as it trims every string attribute, and drops a blank one
  (`ResourceDocumentBinding.cs`).
- A `PUT` that sets `201` without a `Location` gets the request path plus `/{id}`
  (`Endpoints/StandardEndpointFilter.cs`), and the OpenAPI document shows only the `200`.
- `[SelfHostedOnly]` and `[NotSelfHostedOnly]` are checked after binding and validation, and refuse with
  `invalid-value` as if a field were at fault (`Endpoints/StandardEndpointFilter.cs`).
- Documents are read and written with the host's `JsonOptions` (`StatusCodeErrorWriter.cs`,
  `ErrorResponseExceptionHandler.cs`, `ResourceDocument.cs`). No setup call here adds
  `ResourceDocumentJsonConverterFactory` to them, and without it a resource has no `attributes` object.
- A cursor a caller writes by hand can hold a value of the right type that the column cannot take, such as a date
  without `Z` for a PostgreSQL `timestamp with time zone`. The query then fails with a `500`
  (`Querying/CursorQueryable.cs`). A cursor the operation issued never does.
- A list paged by cursor stops at a row whose sort field holds a null character: `ToCursorPage` issues a cursor that
  `Page` refuses (`Querying/CursorQueryable.cs`). A resource document cannot store one, but a row written another way
  can hold one.

## Testing

The unit tests are in `tests/Bitwarden.Server.Sdk.Resources.Tests`, in folders that mirror `src`. The queries the
package builds run on every supported database in `tests/Bitwarden.Server.Sdk.Resources.IntegrationTests`, which needs
Docker unless you configure databases of your own.

```bash
dotnet test --project extensions/Bitwarden.Server.Sdk.Resources/tests/Bitwarden.Server.Sdk.Resources.Tests
dotnet test --project extensions/Bitwarden.Server.Sdk.Resources/tests/Bitwarden.Server.Sdk.Resources.IntegrationTests
```

- **A change to binding must pass on both endpoint builders.** The unit tests compile with the request delegate
  generator. `StandardEndpointFilterTests` and `StandardEndpointConventionTests` map each handler twice: as a method
  group, which the generator intercepts, and through `Runtime(...)`, a `Delegate` the generator can't resolve, which
  the runtime factory builds. `RDG002` is suppressed around those calls only, so any other `Map` call the generator
  can't resolve fails the build.
- Bitwarden.Server.Sdk.Service's tests send requests through a whole service host and build its OpenAPI document. Run
  them when a change alters what a caller sees.

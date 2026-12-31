# Bitwarden.Server.Sdk.Infrastructure

Declarations of the infrastructure a service needs.

- `InfrastructureServiceCollectionExtensions` - `AddInfrastructureRequirement(kind, properties)` for declaring requirements
- `InfrastructureOptions` - Options holding the declared requirements as `JsonObject`s grouped by kind

## Design

### Flow

```mermaid
flowchart LR
    subgraph registration ["Service registration"]
        declare["AddInfrastructureRequirement(kind, properties)"]
        conditional["AddOptions + Configure with dependencies<br/>(e.g. IBitwardenEnvironment)"]
        delegates["Deferred configure delegates<br/>on InfrastructureOptions"]
        declare --> delegates
        conditional --> delegates
    end

    subgraph collection ["When the options are resolved"]
        resolve["A collector or a library resolves<br/>IOptions of InfrastructureOptions"]
        add["Delegates run in registration order,<br/>calling InfrastructureOptions.Add"]
        group["Grouped by kind,<br/>duplicates removed with JsonNode.DeepEquals"]
        resolve --> add --> group
    end

    delegates --> resolve
    group -- "collecting" --> manifest["InfrastructureManifest<br/>(Bitwarden.Server.Sdk.Infrastructure.Testing)"]
    group -- "running service" --> startup["Startup topology check or creation<br/>(Bitwarden.Server.Sdk.MessageBroker)"]
```

### Decisions

- A requirement is a kind plus a `JsonObject` of properties. There is no separate name or identity:
  within a kind the whole object is the identity, and `InfrastructureOptions.Add` skips a
  requirement when `JsonNode.DeepEquals` finds an equal one of the same kind. Requirements are never
  merged, so composite identities such as a topic and subscription need no encoding.
- Requirements are grouped by kind because readers such as chart generators work one kind at a
  time. Kinds are kept in ordinal order and requirements in declaration order within a kind, so a
  new requirement only changes its own kind's section of a saved manifest. The kind is not stored
  in the properties, so `kind` is not a reserved property name.
- `Requirements` is a read-only view over the live collections, so callers cannot add or remove
  requirements without going through `Add`.
- `Add` copies the properties it is given, so callers cannot change a requirement after declaring
  it and the same declaration can be collected more than once.
- Each `AddInfrastructureRequirement` call is a single `Configure<InfrastructureOptions>`
  registration. The configure delegates run only when something resolves `InfrastructureOptions`:
  a collector, or a library in a running service, as `Bitwarden.Server.Sdk.MessageBroker` does at
  startup to check or create its broker's topology.
- `InfrastructureOptions` is public so libraries can use the options pattern directly, for example
  `Configure<TDep>` to decide when the options are resolved whether a requirement exists.
- This package defines no kinds. The library that needs the infrastructure owns its kinds and the
  properties each one carries, as `Bitwarden.Server.Sdk.MessageBroker` does with
  `MessagingRequirements`.

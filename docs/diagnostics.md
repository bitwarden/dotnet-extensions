# Diagnostics

## BW0001

**Title:** Feature flags should be removed once not used
**Severity:** Info
**Category:** Usage
**Package:** `Bitwarden.Server.Sdk.Features`
**Code fix available:** Yes

### Summary

Reported on every `const string` field inside a class marked with `[FlagKeyCollection]`. The diagnostic serves as a reminder to remove a feature flag and all of its usages once the flag has been fully rolled out (or rolled back).

### Details

When a flag is ready to be cleaned up, apply the accompanying code fix. It will:

- Remove the flag field from the `[FlagKeyCollection]` class.
- Replace `IsEnabled(<Flag>)` calls with `true`.
- Remove `RequireFeature(<Flag>)` calls from method chains.
- Remove `[RequireFeature(<Flag>)]` attributes.

### Example

```csharp
[FlagKeyCollection]
public static class FeatureFlags
{
    // BW0001 is reported here
    public const string MyFeature = "my-feature";
}
```

---

## BW0002

**Title:** Flag key value should be non-null or empty
**Severity:** Warning
**Category:** Usage
**Package:** `Bitwarden.Server.Sdk.Features`
**Code fix available:** No

### Summary

Reported when a `const string` field inside a `[FlagKeyCollection]` class has a `null`, empty, or whitespace-only value. Every flag key must have a non-empty string value so the flag can be matched at runtime.

### Example

```csharp
[FlagKeyCollection]
public static class FeatureFlags
{
    // BW0002 is reported here — value is empty
    public const string MyFeature = "";
}
```

**Fix:** Assign a non-empty string literal that matches the flag key registered in your feature flag service.

```csharp
[FlagKeyCollection]
public static class FeatureFlags
{
    public const string MyFeature = "my-feature";
}
```

---

## BW0003

**Title:** Should use `TryAdd` overloads
**Severity:** Warning
**Category:** Usage
**Package:** `Bitwarden.Server.Sdk`
**Code fix available:** Yes

### Summary

Reported when `AddSingleton`, `AddScoped`, or `AddTransient` (and their `AddKeyed*` variants) are called on an `IServiceCollection`. The `TryAdd*` overloads are preferred because they register the service only if no registration for that type already exists, preventing accidental duplicate registrations and making libraries safe to consume multiple times.

### Example

```csharp
// BW0003 reported on the following lines
services.AddSingleton<IMyService, MyService>();
services.AddScoped<IOtherService, OtherService>();
services.AddTransient<IThirdService, ThirdService>();
```

**Fix:** Use the `TryAdd*` equivalents:

```csharp
services.TryAddSingleton<IMyService, MyService>();
services.TryAddScoped<IOtherService, OtherService>();
services.TryAddTransient<IThirdService, ThirdService>();
```

The code fix handles both generic and non-generic overloads, as well as all `AddKeyed*` variants (`TryAddKeyedSingleton`, `TryAddKeyedScoped`, `TryAddKeyedTransient`).

---

## BW0004

**Title:** BitIncludeEnvironment is incompatible with dependent packages
**Severity:** Warning
**Category:** Configuration
**Package:** `Bitwarden.Server.Sdk`
**Code fix available:** No

### Summary

Reported when `BitIncludeEnvironment` is set to `false` while `BitIncludeFeatures` or `BitIncludeWebEssentials` is set to `true`. Both of those packages depend on `Bitwarden.Server.Sdk.Environment`, so `IBitwardenEnvironment` will still be available transitively even though `BitIncludeEnvironment` is `false`. Additionally, `AddBitwardenEnvironment()` will not be called by `UseBitwardenSdk()` in this configuration.

### Example

```xml
<!-- BW0004 is reported for this combination -->
<BitIncludeEnvironment>false</BitIncludeEnvironment>
<BitIncludeFeatures>true</BitIncludeFeatures>
```

**Fix:** Either set `BitIncludeEnvironment` to `true`, or disable the dependent packages:

```xml
<BitIncludeEnvironment>true</BitIncludeEnvironment>
<BitIncludeFeatures>true</BitIncludeFeatures>
```

To suppress the warning if the behavior is intentional:

```xml
<NoWarn>$(NoWarn);BW0004</NoWarn>
```

---

## BW0005

**Title:** Restricted dependency injected at a new site
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when a constructor — classic or primary — takes a parameter of a type marked `[RestrictedDependency]` at a site that is not in that type's committed baseline. A restricted type is being dissolved into owned replacements, so its injection sites may shrink but not grow.

A parameter typed as a type parameter constrained to the restricted type counts the same way: `Consumer<T>(T userService) where T : IUserService` injects it as surely as naming it does.

The site is the type that declares the constructor, so adding, removing or reordering the constructor's other parameters doesn't change it. A second constructor in the same type that also takes the restricted type is a second use.

### Example

```csharp
// BW0005 is reported on the parameter
public class BillingController(IUserService userService);
```

**Fix:** Use the owning team's command or query instead. If the new use is genuinely unavoidable, record it with `[RestrictedDependencyException]` rather than widening the baseline.

---

## BW0006

**Title:** Restricted member used beyond its budget
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when a member of a restricted type is called or referenced more times inside one type than the baseline records, or at all when the member's rule is `AllowExistingUses = false`. A `nameof` is not a use. Uses inside a lambda, local function or query expression count against the type that contains them.

When a type has more uses than its budget, the error marks the last uses in file order, which might not be the ones you added, so check every use in the type.

### Example

```csharp
public async Task Run(User user)
{
    await _userService.CanAccessPremium(user);
    await _userService.CanAccessPremium(user); // BW0006 when the baseline records one use
}
```

**Fix:** Call the `Replacement` named in the message, when there is one.

---

## BW0007

**Title:** Restricted dependency resolved from the service locator
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when a restricted type is resolved through `GetService`, `GetRequiredService`, `GetServices`, their keyed variants, `RequestServices`, or `ActivatorUtilities` at a site not in the baseline. Resolving a restricted type from the container is the same dependency as injecting it, with the coupling hidden.

The method name alone is not enough — `CreateInstance` and `GetService` are ordinary names. The receiver has to be a container: `System.IServiceProvider` or a type implementing it (which covers `HttpContext.RequestServices`, `IServiceScope.ServiceProvider`, `IKeyedServiceProvider` and `ValidationContext`), or the static `ActivatorUtilities`. Instance, extension-method and static forms are all recognized.

Three things are therefore **not** locator resolutions, by design:

- A repository's own helper that happens to share a name, such as `MyOwnFactory.CreateInstance<T>()`. It resolves nothing from a container.
- Reflection through `System.Activator`. A `typeof` naming an implementation is still BW0008.
- Entity Framework's `DbContext.GetService<T>()`, whose receiver is `IInfrastructure<IServiceProvider>` rather than the provider itself.

> A hand-rolled static service locator is also not matched, because a static class cannot implement `IServiceProvider`. If a repository has one, the restricted types it hands out are invisible to this rule — audit for it directly rather than relying on BW0007.

### Example

```csharp
// BW0007 is reported here
var userService = provider.GetRequiredService<IUserService>();

// ...and here: an ASP.NET filter attribute cannot take constructor injection, so it
// reaches for the container instead. The dependency is real either way.
var userService = context.HttpContext.RequestServices.GetRequiredService<IUserService>();
```

---

## BW0008

**Title:** Implementation of a restricted dependency referenced directly
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when a type that implements a restricted type is referenced directly: static member access, `new`, inheritance, `typeof`, or a signature position. Reaching past the abstraction to the implementation defeats the restriction.

An interface that extends a restricted interface counts as an implementation, because it carries every restricted member — otherwise ordinary typed code would route straight around the ratchet. A member such a sub-interface re-declares with `new` maps to no restricted member, so BW0006 stays silent for it, but the site still carries this diagnostic. Declaring the sub-interface is not itself recorded, just as a class implementing a restricted interface is not recorded at its declaration.

Three things are exempt, because none of them is a use of the implementation:

- Type arguments and `typeof` arguments to `IServiceCollection` `Add*` / `TryAdd*` calls, which are registration.
- A `typeof` anywhere inside an attribute argument, such as `[ServiceFilter(typeof(UserService))]`, which is metadata.
- A reference from inside the referenced type itself, which is the type calling itself.

### Example

```csharp
// BW0008 is reported here
return UserService.IsLegacyUser(user);
```

---

## BW0009

**Title:** Restricted dependency escapes its consumer
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when a restricted type leaves the class that holds it: through a non-private field or property, a non-constructor parameter, a return type, a generic argument such as `Lazy<T>` or `Func<T>`, a delegate signature, or a base-constructor argument. A private backing field is storage, not an escape.

A type parameter constrained to the restricted type counts in any of those positions, including buried in one — `Lazy<T> where T : IUserService`. A `this(...)` constructor chain is not an escape: nothing leaves the class, and the constructor it chains to already counts its parameter as injection.

An escape spreads the dependency to code that never asked for it, which is what makes the count hard to bring down.

### Example

```csharp
public abstract class BaseController
{
    // BW0009: every subclass now depends on the restricted type
    protected IUserService UserService { get; }
}
```

---

## BW0010

**Title:** Restricted dependency exception is incomplete
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when `[RestrictedDependencyException]` is missing `Owner`, `Reason`, or an `Expires` in `yyyy-MM-dd` form, or when its first argument is not a `typeof()` of a named type. An invalid exception excepts nothing, so a half-written attribute fails closed and the underlying diagnostic is still reported.

### Example

```csharp
// BW0010: Reason and Expires are missing
[RestrictedDependencyException(typeof(IUserService), Owner = "team-billing")]
public class BillingController;
```

**Fix:**

```csharp
[RestrictedDependencyException(typeof(IUserService),
    Owner = "team-billing", Reason = "PM-12345", Expires = "2026-12-01")]
public class BillingController;
```

---

## BW0011

**Title:** Restricted dependency exception has expired
**Severity:** Warning
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when a valid `[RestrictedDependencyException]` has passed its `Expires` date. A warning rather than an error so that a lapsed expiry does not block unrelated work.

This is the one diagnostic in the family that may be configured below error; BW0016 exempts it.

**Fix:** Remove the use, or renew the date with the owner's agreement.

> This is advisory only. Excepted sites are deliberately kept out of the baselines, so a shrink-only baseline check never sees them either. Nothing chases an expiry automatically.

---

## BW0012

**Title:** Restricted dependency diagnostic suppressed without an exception
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when `[SuppressMessage]` names one of BW0005-BW0017. The attribute silences the diagnostic it names. `#pragma warning disable` is not reported: the family's error ids are not configurable (see BW0016), so a pragma cannot silence them. A pragma that silences BW0011, the expiry warning, is not reported either.

The diagnostic is deliberately reported **without a source location**, because one placed inside the suppressed region would be silenced by the very attribute it is reporting.

> A global `[SuppressMessage]` (assembly or module scope) naming BW0012 silences every BW0012, including the one about itself, because global suppressions reach location-less diagnostics too. A consuming repository should scan its production source for global suppressions of these ids.

> Code Roslyn classifies as generated is not analyzed: nothing in it is counted, baselined or reported. Roslyn treats a tree as generated when it opens with an `<auto-generated>` comment, has a name like `*.g.cs` or `*.designer.cs`, or is marked `generated_code = true` by an `.editorconfig`, and a symbol when it carries `[GeneratedCode]`.

### Example

```csharp
[SuppressMessage("RestrictedDependencies", "BW0005")] // BW0005 is silenced, and BW0012 is reported
public BillingController(IUserService userService) { }
```

**Fix:** Use `[RestrictedDependencyException]` with an owner, reason and expiry. A suppression hides the debt; an exception records who owns it and when it should be gone.

---

## BW0013

**Title:** Baseline entry no longer matches the code
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when a baseline row for this project matches nothing, or fewer uses than its `count`. The budget can then only be spent down deliberately rather than drifting: a removed use has to be committed as a smaller baseline.

Only gated rules are checked. A tracked-only entry — `AllowNewUses = true` — is a snapshot for reporting, so its disappearance is not reported. Such a row is written carrying `"tracked": true`, which is what also keeps it out of the shrink-only comparison in `BudgetRatchet.FindGrowth`: a total the rule allows to rise must not fail the baseline check.

Renaming a type that holds baselined uses, or moving it to another namespace or project, changes the row its uses are counted under, so the build reports BW0013 for the old row and BW0005–BW0009 for the new one until the baseline is regenerated. A shrink-only check reads that as a net-zero move and accepts it. Changing a constructor's or method's parameters, renaming a method, or moving a use to another member of the same type doesn't change the row.

**Fix:** Regenerate the baselines. The message quotes the command configured in `RestrictedDependencyUpdateCommand`.

---

## BW0014

**Title:** Sealed type gained a member
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when a type marked `SealMembers`, `SealNestedTypes` or `SealProperties` declares something the seal covers that is not in its baseline's `declaredMembers`. Freezing the shape is what stops a type that is supposed to be dissolving from growing instead.

The seal covers methods, events, properties and nested types. Fields, constructors and user-defined operators are not covered by it.

Changing a covered member's parameters changes its documentation-comment id, so the build reports it as a new member. A restricted member's signature is frozen along with the rest of the type.

### Example

```csharp
[RestrictedDependency(SealMembers = true)]
public interface IUserService
{
    Task<bool> CanAccessPremium(User user);
    Task DoSomethingNew(User user); // BW0014
}
```

**Fix:** Put the new behavior in the owning team's own type.

---

## BW0015

**Title:** Restricted dependency attribute or baseline is invalid
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported for anything that makes the attribute or baseline unreadable rather than violated:

- `AllowExistingUses = false` combined with `AllowNewUses = true`, which has no meaning.
- A type-level setting such as `SealMembers` or `AllowedPaths` applied to a member.
- An `AllowedPaths` glob that is not a repo-relative forward-slash path, or that ends in `/`.
- A `[RestrictedDependency]` on a member of a type that does not carry the attribute itself, where it governs nothing: member rules are only read off a restricted type.
- A type carrying `[RestrictedDependency]` with no baseline supplied to the compilation.
- Analysis enabled for a project with no baseline supplied at all, which gates nothing. Set `RestrictedDependencyBaselinesPath`, or turn the analysis off for that project.
- Seed types supplied without BW0017 enabled through `CompilationOptions.WithSpecificDiagnosticOptions`, which no baseline tool would do. The build stays enforcing.
- A baseline that is unreadable, malformed, duplicated, or orphaned — its type no longer carries the attribute.

### Example

```csharp
// BW0015: AllowedPaths must use forward slashes, relative to the repository root
[RestrictedDependency(AllowedPaths = new[] { @"src\Core\**" })]
public interface IUserService;
```

---

## BW0016

**Title:** Restricted dependency diagnostic configured below error
**Severity:** Error
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Reported when BW0005-BW0010 or BW0012-BW0016 is configured below error by `.editorconfig`, a global analyzer config, `NoWarn`, or `WarningsNotAsErrors`. BW0011 is exempt because it is a warning by design, and BW0017 because it is configured on and off by baseline tooling.

The configuration has no effect: these ids are not configurable, so the build still fails on the diagnostic it tried to lower, and BW0016 points at the dead line. Bulk keys (`dotnet_analyzer_diagnostic.*`) are equally ineffective but are not reported.

Reported without a location, because the configuration is not in the compilation.

### Example

```ini
# BW0016 is reported
dotnet_diagnostic.BW0005.severity = warning
```

**Fix:** Remove the configuration and use `[RestrictedDependencyException]` on the site instead; an exception exempts one site, with an owner and a date.

> A consuming repository should still check its own build configuration directly. A project can switch the analyzer off entirely, or enter observe mode by naming BW0017 in `WarningsAsErrors` or a ruleset alongside the seed key, and no diagnostic can report either. `DiagnosticConstants.MustRemainErrors` lists the ids such a check covers; BW0017 is not one of them, so check for it separately.

---

## BW0017

**Title:** Restricted dependency observation
**Severity:** Hidden, and disabled by default
**Category:** RestrictedDependencies
**Package:** `Bitwarden.Server.Sdk.RestrictedDependencies`
**Code fix available:** No

### Summary

Not a rule. This is how a repository's baseline tool reads what the analyzer saw, so it can regenerate baselines by hosting the same analyzer the compiler runs rather than a second scanner that could disagree with it.

It is `isEnabledByDefault: false`, so a normal build emits nothing and pays nothing. Compliant code produces no diagnostic by definition, which is why the rows that build a baseline need a channel of their own.

### Details

A tool enables it and names the restricted types, because in observe mode there is no baseline to seed from:

```csharp
var options = compilation.Options.WithSpecificDiagnosticOptions(
    ImmutableDictionary<string, ReportDiagnostic>.Empty.Add(ObservationConstants.DiagnosticId, ReportDiagnostic.Info));
// and AnalyzerConfigConstants.SeedTypes = "Some.Restricted.IType;Another.IType"
```

Both halves are required to enter observe mode, and the analyzer enforces nothing once in it, because it cannot treat the baseline it is rebuilding as the authority. A seed list with the channel left off is not a baseline tool: that build stays enforcing and reports BW0015. Only compiler options can reach `SpecificDiagnosticOptions`, so the seed key alone — which an `.editorconfig` can set — cannot stand a project down. A project file can, by also naming BW0017 in `WarningsAsErrors` or a ruleset; see the note under [BW0016](#bw0016).

Each diagnostic carries one row in `Diagnostic.Properties`, discriminated by `row`: a `usage`, a `declared-member`, an `exception`, or a `restricted-type`. The property names are constants on `ObservationConstants` in the `Bitwarden.Server.Sdk.RestrictedDependencies` namespace, so a tool does not spell them twice.

## BW0018

**Title:** Previous script prefix overlaps the current one
**Severity:** Error
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported when `BitPreviousSqlServerScriptPrefix` and `BitSqlServerScriptPrefix` overlap, meaning one is a prefix of the other. The journal rewrite adopts a journal recorded under an unrelated name, renaming rows that start with the previous prefix. It is anchored to the start of the recorded name, so it is only idempotent when neither prefix contains the other; with overlapping prefixes a second run would rename rows it had already renamed. Both values are build properties, so the overlap is rejected at compile time rather than against a production journal.

### Example

```xml
<!-- BW0018: the new prefix extends the old one -->
<BitPreviousSqlServerScriptPrefix>Bit.Migrator.DbScripts</BitPreviousSqlServerScriptPrefix>
<BitSqlServerScriptPrefix>Bit.Migrator.DbScripts.SqlServer</BitSqlServerScriptPrefix>
```

**Fix:** Set `BitPreviousSqlServerScriptPrefix` to the name the journal actually records, or remove it if the journal already matches this build.

## BW0019

**Title:** More than one package is referenced for the same database provider
**Severity:** Error
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported when a declared provider is served by more than one referenced package. MySQL can come from `Pomelo.EntityFrameworkCore.MySql` or from Microting's fork, `Microting.EntityFrameworkCore.MySql`. The two define the same types in the same namespaces, so the generated code couldn't bind to either, and the runtime dispatch could only ever match one of them.

### Example

```xml
<!-- BW0019 when DatabaseProvider.MySql is declared -->
<PackageReference Include="Pomelo.EntityFrameworkCore.MySql" Version="9.0.0" />
<PackageReference Include="Microting.EntityFrameworkCore.MySql" Version="9.0.8" />
```

**Fix:** Reference only one of the two packages.

## BW0020

**Title:** A declared database provider's package is not referenced
**Severity:** Error
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported when a provider is declared on `[DatabaseSetup]` but none of its EF Core provider packages is referenced. Code is generated for exactly the declared providers, so without the package the generated calls (such as `UseNpgsql`) wouldn't resolve. A provider package that is referenced but not declared is ignored.

### Example

```csharp
// BW0020 when Npgsql.EntityFrameworkCore.PostgreSQL isn't referenced
[assembly: DatabaseSetup<OrderDatabaseContext>([DatabaseProvider.SqlServer, DatabaseProvider.PostgreSql])]
```

**Fix:** Reference the provider's package, or remove the provider from the attribute.

## BW0021

**Title:** The DatabaseSetup context is sealed
**Severity:** Error
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported when the `DatabaseSetup` context is `sealed` while any declared engine is migrated by EF Core. Each EF Core engine gets a generated subcontext derived from the context, which can't derive from a sealed type.

### Example

```csharp
[assembly: DatabaseSetup<OrderDatabaseContext>([DatabaseProvider.PostgreSql])]

// BW0021
public sealed class OrderDatabaseContext(DbContextOptions options) : DbContext(options);
```

**Fix:** Remove `sealed` from the context.

## BW0022

**Title:** The DatabaseSetup context has no constructor taking its options
**Severity:** Error
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported when the context has no non-private constructor that takes exactly one `DbContextOptions` or `DbContextOptions<TContext>` parameter, with no `ref`, `out`, `in` or `params` parameters. The generated subcontexts forward to such a constructor, so without one there is nothing to derive the provider contexts from.

### Example

```csharp
// BW0022: no constructor takes the options
public class OrderDatabaseContext : DbContext
{
    public OrderDatabaseContext(string connectionString) { }
}
```

**Fix:** Add a constructor that takes `DbContextOptions` or `DbContextOptions<TContext>` and passes it to the base class.

## BW0023

**Title:** DesignTimeServices can't be used
**Severity:** Error
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported when `DesignTimeServices` on `[DatabaseSetup]` names a type that doesn't implement `IDatabaseDesignTimeServices`. The generated design-time factories call it to register what the context's constructor needs beyond its options.

### Example

```csharp
// BW0023: TenantServices doesn't implement IDatabaseDesignTimeServices
[assembly: DatabaseSetup<OrderDatabaseContext>([DatabaseProvider.PostgreSql], DesignTimeServices = typeof(TenantServices))]
```

**Fix:** Implement `IDatabaseDesignTimeServices` on the type.

## BW0024

**Title:** SqlServerMigrations is set but SQL Server isn't declared
**Severity:** Warning
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported when `SqlServerMigrations = SqlServerMigrations.EfCore` is set but `DatabaseProvider.SqlServer` isn't among the declared providers. The setting only chooses how SQL Server is migrated, so it has no effect.

### Example

```csharp
// BW0024
[assembly: DatabaseSetup<OrderDatabaseContext>([DatabaseProvider.PostgreSql], SqlServerMigrations = SqlServerMigrations.EfCore)]
```

**Fix:** Declare `DatabaseProvider.SqlServer`, or remove the setting.

## BW0025

**Title:** The DatabaseSetup context needs DesignTimeServices
**Severity:** Error
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported when the constructor the subcontexts forward to takes a parameter beyond its options that has no default, and `DesignTimeServices` isn't set. EF Core tooling constructs the context through the generated design-time factories, which would have nothing to supply that parameter from.

### Example

```csharp
[assembly: DatabaseSetup<OrderDatabaseContext>([DatabaseProvider.PostgreSql])]

// BW0025: nothing supplies ITenantFilter at design time
public class OrderDatabaseContext(DbContextOptions<OrderDatabaseContext> options, ITenantFilter tenants)
    : DbContext(options);
```

**Fix:** Set `DesignTimeServices` to a type implementing `IDatabaseDesignTimeServices` that registers the constructor's dependencies.

## BW0026

**Title:** Migration step breaks the previous release
**Severity:** Warning
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported on a step in an EF Core migration's `Up` that the previous release can't run against while the new release rolls out. Steps on a table created earlier in the same `Up` aren't reported, apart from a foreign key to an existing table.

### Details

The steps reported:

- Dropping or renaming a table, column, schema or sequence, or dropping a primary key.
- Adding a `NOT NULL` column with no default.
- An `AlterColumn` that changes the column's type or store type, shortens it, lowers its precision or scale, makes it `NOT NULL` or nullable, removes the default from a `NOT NULL` column, or changes its collation, character set or computed expression.
- An `AlterColumn` that doesn't give the column's old shape (`oldClrType`), as a hand-written one may not.
- A foreign key from a table created in the same `Up` to an existing table, unless deleting a row of the existing table cascades or sets the reference to `NULL`. The previous release doesn't know the new table, so it can't delete a row the new table refers to.

### Example

```csharp
public partial class RemoveItemsLegacy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
        // BW0026: the previous release may still read or write Legacy
        => migrationBuilder.DropColumn(name: "Legacy", table: "Items");
}
```

**Fix:** Change the schema in steps the previous release can run against, one release at a time:

- **To drop a column:** in one release, stop mapping the property and delete the generated `DropColumn` from its migration. Drop the column in the next release.
- **To rename a column:** add the new column and write both; copy the old values into it and read it; then drop the old column as above.
- **To narrow a column:** add a new column with the new shape and move to it as a rename does.
- **To add a foreign key from a new table to an existing one:** give it `onDelete: ReferentialAction.Cascade` or `ReferentialAction.SetNull`, so the previous release's deletes still work.

The migration that takes the final step still reports BW0026. Suppress it there with `[SuppressMessage("Bitwarden.Database", "BW0026", Justification = "...")]`, naming the release that stopped using what it removes.

## BW0027

**Title:** Migration step adds a constraint to an existing table
**Severity:** Warning
**Category:** Bitwarden.Database
**Package:** `Bitwarden.Server.Sdk.Database`
**Code fix available:** No

### Summary

Reported on a unique index, unique constraint, check constraint or foreign key added in an EF Core migration's `Up` to a table not created earlier in the same `Up`. The migration fails if rows already in the table don't satisfy it, and the previous release's writes fail if they don't while the new release rolls out.

### Example

```csharp
public partial class UniqueItemNames : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
        // BW0027: existing rows may share a name
        => migrationBuilder.CreateIndex(name: "IX_Items_Name", table: "Items", column: "Name", unique: true);
}
```

**Fix:** Check that the rows already in the table satisfy the constraint, and that the previous release can't write a row that breaks it. Then suppress the warning on the migration with `[SuppressMessage("Bitwarden.Database", "BW0027", Justification = "...")]` saying how you know. If either can break it, fix the data or the previous release first, and add the constraint in a later release.

---

## BW0028

**Title:** Referenced project doesn't use Bitwarden.Server.Sdk
**Severity:** Error
**Category:** Configuration
**Package:** `Bitwarden.Server.Sdk`
**Code fix available:** No

### Summary

Reported by the `ListDeploymentFiles` and `WriteDeploymentFiles` targets when a project references, directly or transitively, a project that doesn't use `Bitwarden.Server.Sdk`. Only projects that use the SDK can list their files, so the referenced project's files would be missing from the list, and a change to them wouldn't be counted as needing a deployment. The error names the project that holds the reference and each referenced project that doesn't use the SDK.

### Example

```xml
<!-- MyService.csproj uses Bitwarden.Server.Sdk -->
<ItemGroup>
  <!-- BW0028: SharedLibrary.csproj only uses Microsoft.NET.Sdk -->
  <ProjectReference Include="../SharedLibrary/SharedLibrary.csproj" />
</ItemGroup>
```

**Fix:** Add the SDK to each referenced project the error names. For a library, source generator or analyzer project, also set the [light preset](https://github.com/bitwarden/dotnet-extensions/blob/main/extensions/Bitwarden.Server.Sdk/src/PACKAGE.md#light-preset), so the project doesn't get the SDK's package references. Those packages only support net10.0, so a `netstandard2.0` project fails to restore without it:

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <Sdk Name="Bitwarden.Server.Sdk" />
  <PropertyGroup>
    <BitSdkPreset>light</BitSdkPreset>
  </PropertyGroup>
  ...
</Project>
```

Leave the preset off for a project that wants the SDK's packages.

---

## BW0029

**Title:** BitSdkPreset isn't a preset
**Severity:** Error
**Category:** Configuration
**Package:** `Bitwarden.Server.Sdk`
**Code fix available:** No

### Summary

Reported when a project sets `BitSdkPreset` to a value other than `light`, the only preset. Without this error, the SDK would ignore the value, and the project would get every default package instead of the preset it asked for.

### Example

```xml
<!-- BW0029: "lite" isn't a preset -->
<BitSdkPreset>lite</BitSdkPreset>
```

**Fix:** Set `BitSdkPreset` to `light`, or remove it to use the SDK's defaults:

```xml
<BitSdkPreset>light</BitSdkPreset>
```

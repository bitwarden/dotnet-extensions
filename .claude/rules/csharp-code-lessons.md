---
paths:
    - "**/*.cs"
---

# Lessons from Code Review: C# code

Reviewers raised each of these on a pull request. Check every C# change against them before opening or updating a pull request. How a lesson is added or removed is in the `recording-review-lessons` skill.

-   Brace every `if`, `else`, `for`, `foreach`, `while`, `do`, `using`, `lock` and `fixed` body, even a single `return` or `continue`. `.editorconfig` enforces this, and CI's `dotnet format --verify-no-changes` fails without it. (#493)
-   Don't add a parameter that every caller sets to the same value as another parameter. Use the existing one, and add a new one only when a caller passes something different. (#493)
-   Put each top-level type in its own file, named for it. Nested private types can stay. (#493)
-   Don't give a base type the same name as the type that implements it. If every member of an abstract class is abstract, make it an interface. (#493)
-   Write a code comment only to say why the code does what it does, or what the code can't show: a constraint, a threat, a runtime behavior it relies on. Leave a code comment out when it only restates the next line or the name of the thing it describes. An XML doc says what a member does for its caller, and every public API needs one, even when the name already says it. Code under an extension's `tests/` folder gets none, but a published `*.Testing` package still needs them. (#493, #388)
-   When a change alters what code does, correct or delete every comment and XML doc that described the old behavior, in src and tests, in the same commit. Search for the types, members and terms the change renamed or removed to find them, and read each comment in the files you touched before committing. (#388)
-   A parser that claims to be strict refuses everything the underlying BCL parser also accepts: whitespace, sign and hex prefixes, braces, leading zeros, legacy forms. When a reviewer finds one parser too loose, check every parser in the change for the same thing, not only the one named. (#380)
-   After moving or deleting code, remove any `PackageReference` that is no longer used, in src and tests, and commit the updated lock files. (#380)
-   Keep state that belongs to one async flow in an `AsyncLocal`, never in a field of an object that flows share. A task started inside a scope holds the same object as its parent, so a write on one flow moves them all. Hold an immutable value and replace `.Value`: mutating an object the `AsyncLocal` points at shares it just as widely. (#380)
-   Order a type's members by kind, then access: constants, fields, constructors, properties, then methods, each group public before internal before private. (#413)
-   Name every variable for what it holds, loop indexes and lambda parameters included: `patternIndex`, not `p`. (#413)
-   Read whether a host is self-hosted, and anything else `IBitwardenEnvironment` answers, from `IBitwardenEnvironment`, never from a raw configuration key, so one host can't hold two answers. (#413)
-   Put every error code and title a package writes in `Bitwarden.Server.Sdk.Errors`' `ErrorCodes` and `ErrorTitles` catalog, not in a constant of its own. (#413)
-   Put a type in the package that reads it, not in a shared package where it might be useful. Leave out a type nothing reads yet. Once a package is published, its types and their namespace are public API, and moving or removing one is a breaking change. (#403)
-   Make a value every use must supply a constructor argument, so the compiler requires it, and refuse a value that is out of range in the constructor. A declaration checked only when a request first uses it fails in production instead of at build time. (#403)
-   Keep a default implementation `internal`, and register it from an `Add*()` method with `TryAdd`, so a service can still supply its own. Then a change to the default's constructor stays inside its package. Make public only the interface that services implement or call. (#403)

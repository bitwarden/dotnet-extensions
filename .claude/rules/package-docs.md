---
paths:
    - "extensions/**/src/README.md"
    - "extensions/**/src/PACKAGE.md"
---

# A package's PACKAGE.md and README.md

Each package documents itself in two files in `src/`, beside its csproj, for two readers:

| File             | Reader                                     | Shown on             |
| ---------------- | ------------------------------------------ | -------------------- |
| `src/PACKAGE.md` | an engineer using the package in a service | nuget.org and GitHub |
| `src/README.md`  | an engineer changing the package           | GitHub               |

Say each thing once. A fact is about using the package (PACKAGE.md) or about how it is built and changed (README.md),
never both. README.md opens by pointing at PACKAGE.md for usage and repeats none of it.

## Both files

- Open with the package name as the title, then an `**Audience:**` line naming the reader.
- Use sentence-case headings that name what a reader looks up, and short, plain sentences.
- Describe the code as it is now. Leave out how it came to be, and delete a claim the code no longer makes rather than
  adding a correction.
- Leave out any section that would be empty.

## PACKAGE.md

PACKAGE.md is packed as the NuGet readme, and nuget.org doesn't resolve relative links, so every link in it is an
absolute GitHub URL.

Include, in this order:

1. **About:** what problem the package solves for a consumer, in one to three sentences, and its Bitwarden
   dependencies.
2. **Installing:** the `dotnet add package` command.
3. **Configuration:** only if the package reads settings. A table of setting, default and what it does, and a sentence
   on any setting with a security trade-off.
4. **Key concepts:** the domain model and invariants a consumer must know before using the package.
5. **Usage:** one subsection per task, named as a verb phrase ("Find out who is calling"). Each has a sentence or two,
   the file the sample goes in ("In `Program.cs`:"), a sample that compiles as pasted with the `using` lines it needs,
   and what the package then does for the consumer: a refusal, a startup check, a limit.
6. **Gotchas and constraints:** the things that bite, one bullet each.

Leave out how the package works inside, why it is built the way it is, and anything only a maintainer needs.

## README.md

Include, in this order:

1. One sentence on what the package is, and a link to PACKAGE.md for how to use it.
2. **What belongs here:** what may go in the package, what must not, and the test for deciding.
3. **How it works:** only what the code doesn't make plain: how the main types fit, an ordering or lifetime rule, a
   wire format and where its test vectors are.
4. **Known limitations:** where the package falls short or would surprise a consumer, each naming the source file and
   member. A fix removes its entry.
5. **Testing:** where the tests are, the command to run them, and anything a change must keep passing.

Leave out installing, usage, sample code (test commands are fine) and the meaning of settings; those are PACKAGE.md's.
Leave out file-by-file tables too: each type's XML `<summary>` describes it (#493).

## Packages that predate this layout

Bitwarden.Core and Bitwarden.Extensions.Configuration pack `README.md` as their NuGet readme (`PackageReadmeFile`) and
have no PACKAGE.md. Their README.md is for the consumer and follows the PACKAGE.md rules, absolute links included.
Don't add a PACKAGE.md to either without moving `PackageReadmeFile` with it.

## Mermaid diagrams

- **When:** add a diagram where the reader must follow something that moves between parties or changes state: a request
  or message flow across services, a broker topology, a retry or saga sequence, a lifecycle (#514, #493). Don't draw a
  single call, a list of types or a class hierarchy; a sentence or a table says those better.
- **Where:** a flow a consumer takes part in, or must configure, goes in PACKAGE.md beside the task it explains. A flow
  inside the package, such as a pipeline or middleware order, goes in README.md under "How it works".
- **How much:** one diagram per flow, small enough to read without scrolling, about a dozen nodes or messages at most.
  Split a larger flow into the steps a reader takes. Use `sequenceDiagram` for messages over time and `flowchart` for
  topology or decisions. Name participants by their role in the flow (sending service, message broker, receiving
  service), with the type name in parentheses only where the reader needs it.
- **Keep it true:** a diagram is checked against the code like the prose around it. Redraw it when the flow it shows
  changes, and delete it when the flow is gone.

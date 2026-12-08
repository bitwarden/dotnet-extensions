---
paths:
    - "extensions/**"
---

# A package's docs and comments

Each package documents itself in two files in `src/`, beside its csproj, for two readers. Every code change in a
package checks both, and the XML docs of what it changed, and corrects what the change makes untrue in the same commit.

## The two files

| File             | Reader                                     | Holds                                                               |
| ---------------- | ------------------------------------------ | ------------------------------------------------------------------- |
| `src/PACKAGE.md` | an engineer using the package in a service | what it is for, key concepts, usage by task, configuration, gotchas |
| `src/README.md`  | an engineer changing the package           | what belongs in it, how it works, known limitations, how to test it |

- Say each thing once. A fact is about using the package (PACKAGE.md) or about how it is built and changed
  (README.md), never both. README.md points at PACKAGE.md for usage and repeats none of it.
- PACKAGE.md is packed as the NuGet readme, so every link in it is an absolute GitHub URL.
- Bitwarden.Core and Bitwarden.Extensions.Configuration predate this layout: their csproj packs `README.md`
  (`PackageReadmeFile`), and they have no PACKAGE.md. There, README.md is for the consumer and follows the PACKAGE.md
  rules above, absolute links included. Don't add a PACKAGE.md to either without moving `PackageReadmeFile` with it.
- Open each file with an `**Audience:**` line. Use sentence-case headings, short sentences, and samples that compile as
  pasted, each named by the file it belongs in.
- Describe the code as it is now. Leave out how it came to be, and delete a claim the code no longer makes rather than
  adding a correction.

## XML docs and code comments

- Every public API has an XML doc (`GenerateDocumentationFile`), saying what the member does for its caller: what it
  returns, what it refuses and when. Keep it accurate and short. A doc that is wrong, or longer than what a caller
  needs, is a defect.
- Prefer code that needs no `//` comment: a clearer name, a smaller method, a well-named constant. Write one only for
  what the code can't show: why it does something, a constraint, or a runtime behaviour it relies on.
- Behaviour a consumer relies on goes in PACKAGE.md, and design a maintainer needs goes in README.md, not in a comment.

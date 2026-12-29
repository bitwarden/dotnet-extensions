---
paths:
    - "extensions/**/tests/**"
---

# Lessons from Code Review: tests

Reviewers raised each of these on a pull request. Check every test change against them before opening or updating a pull request. How a lesson is added or removed is in the `recording-review-lessons` skill.

-   For theory cases holding code, SQL or other long strings, use a `TheoryData` class with `[ClassData]`, not `[InlineData]`. Name each case with a `TheoryDataRow` whose `TestDisplayName` says what it is, and lay out long code in a raw string literal. Prefer `TestDisplayName` over a description passed as a value: a value the test never uses is xUnit1026, which this repo builds as an error. Keep `[InlineData]` for short values such as numbers, names or one-word strings. (#514)

    ```csharp
    public sealed class DroppedColumns : TheoryData<string, int>
    {
        public DroppedColumns()
        {
            Add(new TheoryDataRow<string, int>(
                """
                ALTER TABLE [Items]
                    DROP COLUMN [Legacy];
                """,
                1) { TestDisplayName = "Dropping a column" });
        }
    }
    ```

-   Give each branch and each lookup-table row a case where only that branch decides the outcome, and assert the full message text, not only an id. Check that each test actually reaches the state its name claims. (#514, #380)
-   Pin every test container image by digest, with its version in a comment: `"rabbitmq@sha256:…"; // 4.4.1`. When a package has a shared definition of an image, use it. (#493)
-   Don't write XML docs in test projects. Use a `//` only for a reason the code can't show. (#615)

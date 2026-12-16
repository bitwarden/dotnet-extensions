---
name: recording-review-lessons
description: Record a human reviewer's comment as a lesson, or remove a lesson that no longer applies, in this repository's Lessons from Code Review. Use after addressing a human reviewer's comments on a pull request, when a comment applies beyond the pull request it was made on, or when asked to add, record, update or remove a review lesson.
---

# Recording a lesson from code review

The lessons live in three places, each loaded into context when it applies:

- **Lessons from Code Review** in `.claude/CLAUDE.md`: lessons that are not about C# code or tests
- `.claude/rules/csharp-code-lessons.md`: lessons about C# code
- `.claude/rules/test-lessons.md`: lessons about tests

## Adding a lesson

When a human reviewer's comment applies beyond the pull request it was made on, record it in its own pull request. If a tool can check it, enforce it in `.editorconfig`, an analyzer or CI, and list it with the other lessons too when knowing it up front saves a failing CI run. Otherwise, add it to the Lessons from Code Review section, or to the C# code or test lessons rule when it is about C# code or tests.

End each lesson with the pull requests it came from, such as `(#514)`.

## Removing a lesson

Every lesson loads into context, so remove a lesson when the code it guards is gone or a newer lesson replaces it. Remove a lesson a tool enforces once knowing it up front no longer saves a failing CI run.

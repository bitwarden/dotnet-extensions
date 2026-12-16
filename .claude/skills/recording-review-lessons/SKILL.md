---
name: recording-review-lessons
description: Propose a human reviewer's comment as a lesson for this repository's Lessons from Code Review, for the developer to approve, or remove a lesson that no longer applies. Use after addressing a human reviewer's comments on a pull request, or when asked to add, record, update or remove a review lesson.
allowed-tools: Read, Grep, Glob, Edit
---

# Recording a lesson from code review

Claude proposes lessons and the developer decides. Write nothing to a lesson file until the developer approves that lesson.

The lessons live in three places, each loaded into context when it applies:

- **Lessons from Code Review** in `.claude/CLAUDE.md`: lessons that are not about C# code or tests
- `.claude/rules/csharp-code-lessons.md`: lessons about C# code
- `.claude/rules/test-lessons.md`: lessons about tests

## Proposing lessons after a review

Once you have addressed a pull request's human review comments:

1. For each comment from a human reviewer, decide whether it applies beyond the pull request it was made on: would a reviewer raise the same thing on a different change? A request about a convention, a pattern or a process does; a bug in this change's code, or a name chosen for this change alone, does not. Leave out bot comments.
2. Tell the developer which comments you think apply, and for each one draft:
   - the lesson, as one or two plain sentences ending with the pull requests it came from, such as `(#514)`
   - where it goes: a tool check (`.editorconfig`, an analyzer or CI) if a tool can catch it, otherwise the CLAUDE.md section or the C# code or test lessons rule
   - any existing lesson it replaces or overlaps
3. Wait for the developer to approve, reword or drop each one. If you think no comment applies, say so in one line.
4. Record the approved lessons in their own pull request, not the one under review. A lesson a tool enforces is listed with the other lessons too when knowing it up front saves a failing CI run.

## Removing a lesson

Every lesson loads into context, so propose removing a lesson when the code it guards is gone or a newer lesson replaces it, and remove a lesson a tool enforces once knowing it up front no longer saves a failing CI run. Removals follow the same approval and pull request as additions.

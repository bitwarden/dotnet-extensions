---
name: recording-review-lessons
description: Propose a human reviewer's comment as a lesson for this repository's Lessons from Code Review, for the developer to approve, or remove a lesson that no longer applies. Use after addressing a human reviewer's comments on a pull request, or when asked to add, record, update or remove a review lesson.
allowed-tools: Read, Grep, Glob, Edit
---

# Recording a lesson from code review

Claude proposes lessons and the developer decides. Write nothing to a lesson file until the developer approves that lesson.

The lessons live in three places:

- **Lessons from Code Review** in `.claude/CLAUDE.md`: lessons that are not about C# code or tests
- `.claude/rules/csharp-code-lessons.md`: lessons about C# code
- `.claude/rules/test-lessons.md`: lessons about tests

## Proposing lessons after a review

Once you have addressed a pull request's human review comments:

1. Read all three lesson files, and `.editorconfig` for checks already enforced. The two rules load only for matching paths, so don't rely on them being in context.
2. For each comment from a human reviewer, decide whether it applies beyond the pull request it was made on: would a reviewer raise the same thing on a different change? A request about a convention, a pattern or a process does; a bug in this change's code, or a name chosen for this change alone, does not. Leave out bot comments.
3. Tell the developer which comments you think apply, and for each one draft:
   - the lesson, as one or two plain sentences ending with the pull requests it came from, such as `(#514)`
   - where it goes: a tool check (`.editorconfig`, an analyzer or CI) if a tool can catch it, otherwise the CLAUDE.md section or the C# code or test lessons rule; a lesson a tool enforces is listed there too when knowing it up front saves a failing CI run
   - any existing lesson it replaces or overlaps; when one already covers the comment, propose adding the pull request number to that lesson instead of a new lesson
4. Wait for the developer to approve, reword or drop each one. If you think no comment applies, say so in one line.
5. Record the approved lessons in their own pull request, not the one under review. Before editing, check that the working tree is on a new branch from `main`, not the branch under review; if it isn't, tell the developer and wait.

## Removing a lesson

Every lesson loads into context, so propose removing a lesson when the code it guards is gone or a newer lesson replaces it, and propose removing a lesson a tool enforces once knowing it up front no longer saves a failing CI run. Before proposing a removal, search the code to confirm that what the lesson guards is gone, and name what remains if it isn't. Removals follow the same approval and pull request as additions.

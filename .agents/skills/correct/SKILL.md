---
name: correct
description: Make a mistake impossible to repeat, or capture what a long task taught. Use when addressing a review correction, a repeated mistake or a change to repository rules, and after a long or difficult task.
---

1. Reproduce the mistake and find its other occurrences (`git grep`, `git log -S`). Agents copy
   what the tree shows, so fix every occurrence, not only the reported one.
2. Fix it where it originates, then make a recurrence fail the build or a test instead of
   adding prose. Prefer, in order: a single owner for the data, a type that rules out the
   invalid value, a project boundary, a banned API (`src/BannedSymbols.txt`,
   `tests/BannedSymbols.txt`) or an existing analyzer rule made an error in `.editorconfig`
   (a .NET SDK rule first, then StyleCop.Analyzers or Meziantou.Analyzer), an MSBuild check in
   `Directory.Build.targets`, an analyzer in `tools/Kiji.Analyzers` for a rule only Kiji has,
   a behavior test in the lowest test project that can hold it, a test in
   `tests/Kiji.RepositoryTests`. A failure message says what to do instead. Another analyzer
   package needs an MIT or Apache-2.0 license; leave its rules that repeat an SDK rule off.
3. Show the check failing on the original mistake and passing on the fix, and put both in the
   pull request. A new KR check keeps a test that makes it fail (`Kiji.Analyzers.Tests`, or
   `ProjectBoundaryTests` for MSBuild checks). Drive user-visible behavior with `verify-site`.
4. When old occurrences cannot all go in this change, block new ones first and keep a baseline
   that only goes down. Suppressions stay as narrow as one member, give their reason in the
   suppression, and need the reviewer's approval in the pull request.

5. A mistake that a rule in AGENTS.md, a skill or a contract already forbade is a repeat:
   the prose failed, so move the rule up the order in step 2 in the same change.
6. Asked to find mistakes rather than fix one, read recent commits, reverts and review
   comments, group the mistakes into classes (a class counts once it has happened twice), and
   fix the most frequent classes first, one commit each.

After a long or difficult task, route what the next agent would otherwise rediscover (a
command, a quirk, a measured dead end) to the skill or contract that owns that area. Keep
only what will hold in six months; what a check could enforce becomes the check.

Only a decision that needs judgment and cannot be checked goes into AGENTS.md or a skill;
remove prose a new check makes redundant.

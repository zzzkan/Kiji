---
name: correct
description: Make a mistake impossible to repeat. Use when addressing a review correction, a repeated mistake or a change to repository rules, and after a long task.
---

1. Reproduce the mistake and find its other occurrences (`git grep`, `git log -S`). Agents copy
   what the tree shows, so fix every occurrence, not only the reported one.
2. Fix it where it originates, then make a recurrence fail the build or a test instead of
   adding prose. Prefer, in order: a single owner for the data, a type that rules out the
   invalid value, a project boundary, a banned API (`src/BannedSymbols.txt`,
   `tests/BannedSymbols.txt`) or an existing analyzer rule made an error in `.editorconfig`
   (a .NET SDK rule first, then StyleCop.Analyzers or Meziantou.Analyzer), an MSBuild check in
   `Directory.Build.targets`, an analyzer in `tools/Kiji.Analyzers` for a rule only Kiji has,
   a behavior test in the lowest test project that can hold it, for an ordering mistake a
   model configuration that must violate its invariant (`model`), a test in
   `tests/Kiji.RepositoryTests`. A failure message says what to do instead. Another analyzer
   package needs an MIT or Apache-2.0 license; leave its rules that repeat an SDK rule off.
3. Show the check failing on the original mistake and passing on the fix, and put both in the
   pull request. A new KR check keeps a test that makes it fail (`Kiji.Analyzers.Tests`, or
   `ProjectBoundaryTests` for MSBuild checks). Drive user-visible behavior with `verify-site`.
4. When old occurrences cannot all go in this change, block new ones first and keep a baseline
   that only goes down. Suppressions stay as narrow as one member, give their reason in the
   suppression, and need the reviewer's approval in the pull request.

5. A mistake a written rule already forbade means the prose failed: encode it per step 2.

After a long task, put what the next agent would rediscover (a command, a quirk, a measured
dead end) in the skill or contract that owns the area.

Only a decision that needs judgment and cannot be checked goes into AGENTS.md or a skill;
remove prose a new check makes redundant.

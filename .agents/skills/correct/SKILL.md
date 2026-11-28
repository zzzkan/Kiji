---
name: correct
description: Use when addressing a review correction, a repeated mistake or a change to repository rules.
---

1. Reproduce the mistake and find its other occurrences (`git grep`, `git log -S`). Agents copy
   what the tree shows, so fix every occurrence, not only the reported one.
2. Fix it where it originates, then make a recurrence fail the build or a test instead of
   adding prose. Prefer, in order: a single owner for the data, a type that rules out the
   invalid value, a project boundary, an existing diagnostic or banned API
   (`src/BannedSymbols.txt`, `tests/BannedSymbols.txt`), an MSBuild check in
   `Directory.Build.targets`, an analyzer in `tools/Kiji.Analyzers`, a behavior test in the
   lowest test project that can hold it, a test in `tests/Kiji.RepositoryTests`. A failure
   message says what to do instead.
3. Show the check failing on the original mistake and passing on the fix, and put both in the
   pull request. A new KR check keeps a test that makes it fail (`Kiji.Analyzers.Tests`, or
   `ProjectBoundaryTests` for MSBuild checks). Drive user-visible behavior with `verify-site`.
4. When old occurrences cannot all go in this change, block new ones first and keep a baseline
   that only goes down. Suppressions stay as narrow as one member, give their reason in the
   suppression, and need the reviewer's approval in the pull request.

Only a decision that needs judgment and cannot be checked goes into AGENTS.md or a skill;
remove prose a new check makes redundant.

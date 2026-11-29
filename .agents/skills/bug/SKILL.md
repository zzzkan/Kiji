---
name: bug
description: Fix a Kiji defect, such as wrong or stale output, a crash, a failed publish or dev server behavior that differs from docs/content. Use when something does not work the way an author was told it would.
---

1. Reproduce it on the author path before changing code: a test in the lowest project that
   can hold it, or `verify-site` when only a real site shows it. If it will not reproduce,
   tighten the conditions or log the state until it does. A fix without a reproduction is a
   guess and does not ship.
2. Find the first wrong decision, not the place the symptom surfaced. Ask whether the state
   that triggered it is legitimate: if it is, handle it where the code broke; if it should
   never exist, a guard there hides the bug, so find what produced it. Retries, swallowed
   exceptions, clamped values and "if null, skip" are the usual ways to hide one. Rendering
   when incremental state is ambiguous is a legitimate fallback, not a hidden bug.
3. When two fixes that share one premise have failed, write the premise down in one sentence
   and test it directly before writing a third.
4. Search for the same fault elsewhere (`git grep`, `git log -S`) and fix the pattern.
5. Commit the failing test first and the fix on top, in the same pull request. For
   incremental reuse bugs, also add the edit kind to `IncrementalEquivalenceTests` if its
   generator could not produce it.
6. If finding the cause took a deep dig, propose the always-on signal (a log line, a check,
   an exception message) that would have shown it at first look.

Done: the reproduction fails on the base and passes with the fix, and the pull request shows
both outputs and names the docs/content page whose promise it restores.

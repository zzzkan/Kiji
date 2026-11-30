---
name: bug
description: Fix a Kiji defect, such as wrong or stale output, a crash, a failed publish or dev server behavior that differs from docs/content. Use when something does not work the way an author was told it would.
---

1. Reproduce it first, with a test in the lowest project that can hold it or with
   `verify-site`. No reproduction, no fix. When only a schedule or an interruption triggers
   it, find the trace with `model`, then force that schedule in the test.
2. Fix the first wrong decision, not where the symptom surfaced. If the triggering state
   should never exist, a guard hides the bug; find what produced it.
3. After two failed fixes that share a premise, write the premise down and test it.
4. Fix every occurrence (`git grep`, `git log -S`).
5. Commit the failing test before the fix. If `IncrementalEquivalenceTests` could not
   produce the edit that triggered a reuse bug, add that edit kind.
6. If the cause took digging, propose the log line or check that would have shown it.

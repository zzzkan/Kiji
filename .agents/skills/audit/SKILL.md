---
name: audit
description: Check that docs/content, the contracts and the skills still describe what Kiji does, and fix the drift. Use periodically, after large refactors or releases, or when asked to audit the docs, the feature map or the agent guidance.
---

Edit only docs/content, `.agents/` and the verify-site helpers. Behavior that differs from
the docs is either drift (fix the page) or a product regression (report it with a
reproduction; never rewrite the page to match a bug).

1. Run `dotnet test -c Release` in `tests/Kiji.RepositoryTests`: `GuidanceTests` reports stale
   paths, tests and checks in guidance and untagged contract statements.
2. For each directory under docs/content that describes behavior, read the source behind it
   (one read-only subagent per feature when there are many) and list claims the code
   contradicts, with file and line.
3. Drive every feature at least once with `verify-site`: one docs publish, one dev server
   session with a content edit, and the journeys step 2 doubted. Run its doctor before the
   first drive and after any failure.
4. In the contracts, look for `[untested]` statements a test can now cover and `[judgment]`
   statements a check could decide; add the test and retag, and lower the baseline in
   `GuidanceTests` when an `[untested]` goes.
5. Classify each finding: doc drift (fix it), harness gap (fix the verify-site helper and
   drive it again), product regression (report it), or unreachable here (name the
   prerequisite).

Outcome, stated once: clean (nothing to change, no pull request), changed (one pull request
of proven corrections, evidence under `artifacts/verify/`), or blocked (say what stopped it).

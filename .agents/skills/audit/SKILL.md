---
name: audit
description: Check that docs/content, the contracts and the skills still describe what Kiji does, and fix the drift. Use periodically, after large refactors or releases, or when asked to audit the docs, the feature map or the agent guidance.
---

Edit only docs/content, `.agents/` and the verify-site helpers. Behavior that differs from a
page is drift (fix the page) or a regression (report it; never document a bug).

1. Run `tests/Kiji.RepositoryTests`.
2. For each docs/content directory, read the source behind it and list contradicted claims
   with file and line.
3. Drive every feature once with `verify-site`, including the claims step 2 doubted.
4. Read each model's README mapping (`tests/CachePublish`) against the source it names and
   run its checker; drift goes through `model`.
5. Turn `[untested]` contract statements into tests where you can, and lower the baseline in
   `GuidanceTests`.

Report clean, changed (one pull request with evidence under `artifacts/verify/`) or blocked,
and name what was not covered.

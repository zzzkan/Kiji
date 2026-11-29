---
name: review
description: Review a Kiji diff by trying to break it, keeping only findings a run proves. Use before opening a pull request for your own change, when asked to review a branch or pull request, or for a small diff you do not trust.
---

Scope is what you were given, or else the branch diff from its merge base with `main`,
working tree included. Report findings; do not fix them in this pass.

1. State the change's intent in two sentences, from the request, commits and pull request.
2. Find the one fact the change is safe because of ("the planner still compares this
   dependency kind", "no caller passes null here"). Prove it by running real code: a test, a
   script under `artifacts/`, or a published site. Say how far you got: asserted, pointed at
   a line, walked through, ran, or reproduced on a real site.
3. Try to break it where grep stops: another project reading the same file or manifest,
   cancellation and failure paths, the dev server as well as publish, Windows paths, a second
   checkout reusing `.kiji/cache`, the packed package rather than a project reference.
4. For changes to reuse, caching or the publish path, first try to make it emit stale
   output: add the edit kind the change touches to `IncrementalEquivalenceTests` and run it.
5. Keep a finding only with the command that shows it, its output, and the output the intent
   requires. Drop style, naming and risks that need a future change to matter. No findings is
   a valid result.

Report: the intent, the safety fact with its proof or "unproven", each verified finding with
command, output and expected output, and what you checked and cleared. The pull request's
`Blast radius` section carries the safety fact and its proof.

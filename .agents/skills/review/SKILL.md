---
name: review
description: Review a Kiji diff by trying to break it, keeping only findings a run proves. Use before opening a pull request for your own change, when asked to review a branch or pull request, or for a small diff you do not trust.
---

Scope: what you were given, or else the branch diff from its merge base with `main`. Report;
do not fix.

1. Find the one fact the change is safe because of, and prove it by running code. Say how
   far the proof got: asserted, pointed at a line, ran, or reproduced on a real site.
2. Try to break it where grep stops: failure and cancellation paths, the dev server, Windows
   paths, another checkout reusing `.kiji/cache`, the packed package.
3. For reuse, caching or publish changes, add the touched edit kind to
   `IncrementalEquivalenceTests` and run it. When the diff touches source a model's README maps,
   read that mapping against the diff and run the model's checker (`model`).
4. Keep a finding only with its command, its output and the expected output.

The safety fact and its proof go in the pull request's Blast radius section.

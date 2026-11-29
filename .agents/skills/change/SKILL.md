---
name: change
description: Add or change author-facing behavior or public API in Kiji, such as a new builder extension, option, component, content feature or publish behavior. Use before writing the code, when what authors write or get will differ afterward.
---

1. Write the author's side first: the docs/content page section and the `Program.cs` or
   component code an author would write. Follow the host builder shape in AGENTS.md, and
   prefer a convention to a new option. Each option, API and layer needs an author who cannot
   do without it; if none can be named, say so and stop.
2. Sketch two shapes for the code (types, signatures, owning project) and pick the one where
   each piece of state has one owner, each task has one way to do it, and callers know least.
   When the choice turns on behavior or speed an experiment can show, build both in
   `artifacts/` and decide from what they do.
3. Remove what the change makes dead before adding the new code, and migrate internal
   callers in the same change instead of keeping both paths. A public break needs
   `Compatibility` in the pull request and its entry in `src/Kiji/CompatibilitySuppressions.xml`.
4. Build the change with its tests in the lowest test project that can hold them. A new input
   or output that pages read follows `.agents/contracts/incremental-build.md`; extend
   `IncrementalEquivalenceTests` with an edit of that input.
5. Run `review` on the diff, then `verify-site` for the journeys on the page you changed.

Done: the docs/content page, the code and its tests change together, and the pull request
shows the author journey driven on a real site.

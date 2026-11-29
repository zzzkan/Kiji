---
name: change
description: Add or change author-facing behavior or public API in Kiji, such as a new builder extension, option, component, content feature or publish behavior. Use before writing the code, when what authors write or get will differ afterward.
---

1. Write the author's side first: the docs/content section and the code an author writes.
2. Sketch two shapes (types, signatures, owning project) and pick the one where each piece
   of state has one owner and callers know least. Build both in `artifacts/` when behavior or
   speed decides.
3. Delete what the change makes dead and migrate internal callers in the same change. A
   public break needs an entry in `src/Kiji/CompatibilitySuppressions.xml` and the pull
   request's Compatibility section.
4. A new input or output that pages read follows `.agents/contracts/incremental-build.md`
   and gets an edit kind in `IncrementalEquivalenceTests`.
   A new step that writes, replaces or deletes shared cache state is ordered in its model
   (`model`) before the C# is written.
5. Run `review`, then `verify-site` on the journeys of the page you changed.

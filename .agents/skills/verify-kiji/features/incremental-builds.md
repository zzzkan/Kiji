# Incremental builds

The first publish renders every page; later publishes reuse a page's HTML when nothing it
depends on changed, and always write a complete site. The `Kiji.Build` log reports how many
pages were generated, reused, and re-rendered without a change.

## Sub-features

- `incremental-no-change` reuses every page when nothing changed.
- `incremental-one-edit` re-renders only the pages that depend on an edited Markdown file.
- `incremental-complete-output` writes every page even when all are reused.
- `incremental-clean` renders everything after `dotnet clean`.

## How to get to it (user POV)

- Run `dotnet publish -o dist` twice in a site project.
- Edit a Markdown file between publishes.
- Run `dotnet clean` to drop the caches.

## Driving it with dotnet and the VerifySite helpers

Preconditions:

- Baseline preconditions from the README.
- No content file is modified.

- **Full render.** Run `dotnet clean docs -c Release` and
  `dotnet publish docs -c Release -o artifacts/verify/<run>/full`. The log says
  `Generated 19 pages (0 unchanged, ...)`.
- **No change.** Run `dotnet publish docs -c Release -o artifacts/verify/<run>/again`. The log
  says `Generated 0 pages (19 unchanged, skipped, 0 re-rendered but unchanged)`, and
  `diff -r artifacts/verify/<run>/full artifacts/verify/<run>/again` prints nothing.
- **One edit.** Copy `docs/content/routing/index.md` to `artifacts/verify/<run>/`, append
  `<marker>` to it, and run `dotnet publish docs -c Release -o artifacts/verify/<run>/edited`.
  The log says `Generated 1 pages (16 unchanged, skipped, 2 re-rendered but unchanged)`, and
  `grep -rl <marker> artifacts/verify/<run>/edited` lists only `artifacts/verify/<run>/edited/docs/routing/index.html`.
- **Restore.** Copy the saved file back and publish once more. The marker is gone from the new
  output.

## Gotchas

- The two pages re-rendered but unchanged in the one-edit journey are Routing's previous and
  next articles, which receive it as a parameter. Their HTML does not change, so they count as
  unchanged output.
- A publish to a new directory reuses the cache; output-directory names do not reset it.
- Code changes render every page. Verify reuse after the build that includes your code
  change, not across it.
- Restoring `.kiji` in another checkout, a CI clone or another OS is not a journey on `docs/`;
  the portable cache scenarios in `tests/Kiji.PackageTests` cover it with a packed consumer.

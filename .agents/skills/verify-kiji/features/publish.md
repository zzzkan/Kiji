# Publish a static site

`dotnet publish -o <dir>` writes the whole site as static files: one `index.html` per route,
`404.html` from `UseNotFoundPage`, `sitemap.xml` from `AddSitemap`, static assets and
processed images. Only the exit code fails a publish.

## Sub-features

- `publish-pages` writes one HTML file per route.
- `publish-not-found` writes `404.html` from the not-found page.
- `publish-sitemap` writes `sitemap.xml` with absolute URLs from `SiteInfo.BaseUrl`.
- `publish-assets` copies static web assets and scoped CSS.
- `publish-failure` exits nonzero when the site cannot be generated.

## How to get to it (user POV)

- Run `dotnet publish -o dist` in the site project.
- Run `dotnet publish <project> -c Release -o <dir>` from elsewhere.

## Driving it with dotnet and the VerifySite helpers

Preconditions:

- Baseline preconditions from the README.
- `artifacts/verify/<run>/site` does not exist.

- **Publish.** Run `dotnet publish docs -c Release -o artifacts/verify/<run>/site > artifacts/verify/<run>/publish.log 2>&1; echo "exit $?"`.
  It prints `exit 0` and the log contains
  `Generated N pages (M unchanged, skipped, K re-rendered but unchanged)`, where N + M + K is 19.
- **Pages.** Run `ls artifacts/verify/<run>/site artifacts/verify/<run>/site/docs`. The site
  root holds `index.html`, `404.html`, `sitemap.xml`, `css/`, `js/` and `_images/`; `docs/`
  holds one directory per `docs/content` directory, 17 in all.
- **Not-found page.** Run `grep -o "<title>[^<]*" artifacts/verify/<run>/site/404.html`. It
  prints `<title>Not found - Kiji`.
- **Sitemap.** Run `grep -c "<loc>" artifacts/verify/<run>/site/sitemap.xml` and
  `grep -o "<loc>[^<]*" artifacts/verify/<run>/site/sitemap.xml | head -3`. 19 URLs (every page
  but 404), each starting with `https://kiji-docs.zzzkan.workers.dev/`.
- **Failure.** Copy a content file aside, break its front matter (delete the closing `---`),
  publish to `artifacts/verify/<run>/broken`, and restore the file. The publish exits nonzero
  and error `KIJI1009` names the file.

## Gotchas

- `Generated 0 pages (20 unchanged, ...)` is a correct publish: a new output directory still
  reuses `.kiji/cache`. Count N + M + K, or run `dotnet clean docs -c Release` first when a full
  render matters.
- MSBuild shows Kiji's log as high-importance messages, which a terminal hides; Kiji's own
  error format is not an MSBuild error. Judge success by the exit code, not by the absence of
  `error`.
- After restoring a file broken for the failure journey, the next publish renders that page
  again. Expect it in the counts.

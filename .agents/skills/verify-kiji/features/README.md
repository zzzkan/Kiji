# Kiji verification map

This directory is the maintained source for verifying Kiji the way a site author uses it.
`docs/content` is the specification: one directory per author-facing feature, named as
authors and issues name them. Each file below drives the journeys of one or more of those
pages on the `docs/` site.

## Baseline preconditions

- The working tree builds: `dotnet build docs -c Release` succeeds.
- No dev server from this run is running:
  `dotnet pwsh tests/VerifySite/dev-server.ps1 doctor docs http://127.0.0.1:8090` fails with
  `Not running`.
- `git status --short` shows only the change under verification.

## Driving conventions

- Run every command from the repository root.
- Serve on `http://127.0.0.1:8090` unless a journey needs another URL.
- Treat commands as literal. Replace only `<run>` and `<marker>`.
- Restore every content file a journey edits, after failures too.

## Proof and skip reporting

- Publish proof is the `Kiji.Build` log lines plus the files they describe.
- HTTP proof is the request, the status code and the body fragment asserted.
- Edit proof shows the marker appearing and then disappearing after the restore.
- Record the feature file and entry point with every artifact under
  `artifacts/verify/<run>/`.
- Report an entry point that cannot run here with the command and the unmet precondition. Do
  not report it as verified through another path.

## Feature entry contract

Each feature file starts with an H1 title and one paragraph describing the author-visible
behavior, then exactly four H2 sections in this order: `Sub-features`,
`How to get to it (user POV)`, `Driving it with dotnet and the VerifySite helpers`,
`Gotchas`. Keep Kiji internals out: name author paths, commands and observable proof.

## Features

- [Publish a static site](./publish.md) covers `dotnet publish` output, the not-found page and
  the sitemap (docs/content/deployment).
- [Routing](./routing.md) covers fixed, parameterized and not-found routes in published
  output and on the dev server (docs/content/routing).
- [Incremental builds](./incremental-builds.md) covers no-change and one-edit publishes
  (docs/content/incremental-builds).
- [Dev server live reload](./dev-server.md) covers `dotnet watch` serving and content edits
  reaching the page (docs/content/getting-started).
- [Markdown and images](./markdown-images.md) covers front matter, Markdown bodies and
  responsive images (docs/content/markdown).

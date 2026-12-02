---
name: verify-kiji
description: Prove a Kiji change works the way a site author uses it, by publishing (dotnet publish) and serving (dotnet watch) a real Kiji site, docs/ by default, and capturing evidence. Use after a change to author-visible behavior, before claiming it works, and to produce the evidence a pull request carries.
---

# Verify Kiji on a real site

Kiji's user is a site author. What they touch is `dotnet publish` (writes a static site) and
`dotnet watch` (dev server with live reload) on their own Razor project. The `docs/` project
is a real Kiji site that references the local Kiji source, so it shows your working tree.
It runs IL; ReadyToRun and package restore behavior need `tests/Kiji.PackageTests` instead.

Drive a real site for what `Kiji.Tests`, `Kiji.PackageTests` and CI's docs publish do not
show. When a journey keeps being driven by hand, add a test.

Run every command from the repository root. Pick a run name such as `2026-12-01-routing` and
use it as `<run>` throughout.

## Launch

Publish (one-shot, no server):

```pwsh
dotnet publish docs -c Release -o artifacts/verify/<run>/site
```

It is done when the output contains `Kiji.Build` and
`Generated N pages (M unchanged, skipped, K re-rendered but unchanged)`. The docs site has 19
pages (17 under `/docs/`, `/`, and `404.html`). A publish to a new directory still reuses
`.kiji/cache`; run `dotnet clean docs -c Release` first when a journey needs a full render.

Serve:

```pwsh
dotnet pwsh tests/VerifySite/dev-server.ps1 start docs http://127.0.0.1:8090
```

It prints `ready: <url> (process <id>, log <path>)` once the `dotnet watch` log says
`Dev server started` (up to 180 s on a cold build). The helper refuses a URL that already
answers, so it never drives a server it did not start. Use a port other than 8080 when the
author may be running their own server there. Do not run two servers for the same project at
once: they share its `obj/`, `bin/` and `.kiji/dev-site` (inferred, not tested).

## Doctor

```pwsh
dotnet pwsh tests/VerifySite/dev-server.ps1 doctor docs http://127.0.0.1:8090
```

Healthy prints `healthy: GET <url>/ -> 200`. It fails when no live process from this helper is
recorded, when `/` answers anything but 200, 301, 302 or 404, or when the log contains
`error` or `Unhandled exception`. Run it first whenever anything looks off. If doctor
rejects a server, `stop` and `start` again instead of driving it.

## Drive

- HTTP: `curl -s -o /dev/null -w '%{http_code}' <url><path>` for status, `curl -s <url><path>`
  for the body. Pages live at their routes under BaseUrl's path. The docs site's BaseUrl has
  no path, so its pages are `/` and `/docs/<slug>/`, where `<slug>` is a directory name under
  `docs/content`.
- Browser: `node tests/VerifySite/screenshot.mjs <url> <out.png> [width] [height]` uses the
  preinstalled Playwright. It prints a JSON report and exits 1 on an HTTP error, a page script
  error or a failed same-origin request. The docs site loads its syntax highlighter from a CDN
  that a sandbox may block; that failure is not a Kiji failure.
- Content edits: copy the file into `artifacts/verify/<run>/`, append a unique marker, poll
  once a second until the marker appears (about 2 s on the dev server), then copy the file back
  and poll until the marker is gone.
- Feature recipes: [features/README.md](features/README.md). Name the docs/content pages a
  change touches and drive every entry point their feature file lists.

## Evidence

- Record each step as the command and its output under `artifacts/verify/<run>/` (gitignored):
  publish logs, status codes, response bodies or grep results, screenshots.
- Exercise the author path only: `dotnet publish`, `dotnet watch`, HTTP, a browser. Never
  call Kiji APIs directly or read `.kiji/` internals as proof.
- Capture the action and the resulting state: the edit and the page that shows it, the publish
  log and the files it wrote.
- Name a journey that cannot run here instead of substituting a weaker one. A journey that
  also fails on unchanged `main` is a product bug to report, not a verification failure.
- Cite the docs/content pages each journey covers.

## Cleanup

```pwsh
dotnet pwsh tests/VerifySite/dev-server.ps1 stop docs http://127.0.0.1:8090
```

`stop` kills the whole process tree it started and prints `stopped process <id>`. Stopping
only `dotnet watch` leaves an inner process that restarts the site, so never stop servers by
name or with `kill` on a guessed PID. Restore every edited file, then check that
`git status --short` shows only your intended changes. Do this after failures too. Cleanup
never deletes `artifacts/verify/<run>/`; the evidence stays there.

## Helpers

- `tests/VerifySite/dev-server.ps1 start|doctor|stop [project] [url]`: defaults `docs` and
  `http://127.0.0.1:8080`. State and the `dotnet watch` log live in
  `artifacts/verify/dev-server-<port>/`.
- `tests/VerifySite/screenshot.mjs <url> <out.png> [width] [height]`.
- CI checks both helpers against docs with
  `dotnet pwsh tests/VerifySite/Verify-DevServerDriver.ps1 [-Screenshot <png>]` on Windows and
  Linux; it skips itself on GitHub's macOS runners, where `dotnet watch` stalls. Run it after
  changing either.

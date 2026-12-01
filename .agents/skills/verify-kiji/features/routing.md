# Routing

Kiji generates one HTML file per route: fixed `@page` routes need no registration,
parameterized routes get one page per parameter set from `AddPageParameters`, and
`UseNotFoundPage` supplies the 404 page. The dev server serves the same routes.

## Sub-features

- `route-fixed` serves `@page "/"` as `index.html`.
- `route-parameterized` serves `@page "/docs/{Slug}/"` once per Markdown article.
- `route-not-found` answers unknown paths with 404 and the not-found page.
- `route-trailing-slash` redirects a route without its trailing slash.

## How to get to it (user POV)

- Open the published `index.html` or `docs/<slug>/index.html` from `dotnet publish` output.
- Request `/`, `/docs/<slug>/` or an unknown path from `dotnet watch`.

## Driving it with dotnet and the VerifySite helpers

Preconditions:

- Baseline preconditions from the README.
- A publish from [publish.md](./publish.md) exists at `artifacts/verify/<run>/site`.
- `dotnet pwsh tests/VerifySite/dev-server.ps1 start docs http://127.0.0.1:8090` printed
  `ready`.

- **Published fixed route.** Run `test -f artifacts/verify/<run>/site/index.html && echo ok`.
  It prints `ok`.
- **Published parameterized routes.** Run
  `ls artifacts/verify/<run>/site/docs | wc -l` and `ls docs/content | wc -l`. Both print 17,
  and each directory holds `index.html`.
- **Served routes.** Run
  `for p in / /docs/routing/ /docs/no-such-page/ /docs/routing; do echo "$p $(curl -s -o /dev/null -w '%{http_code}' http://127.0.0.1:8090$p)"; done`.
  It prints `/ 200`, `/docs/routing/ 200`, `/docs/no-such-page/ 404` and `/docs/routing 302`.
- **Not-found body.** Run
  `curl -s http://127.0.0.1:8090/docs/no-such-page/ | grep -o "<title>[^<]*"`. It prints
  `<title>Not found - Kiji`.
- **Proof.** Run
  `node tests/VerifySite/screenshot.mjs http://127.0.0.1:8090/docs/routing/ artifacts/verify/<run>/routing.png`.
  The screenshot shows the Routing page.

## Gotchas

- The docs site has no BaseUrl path. To verify subpath behavior, publish a site whose BaseUrl
  has a path; the dev server then returns 404 outside that path.
- A 302 for a slashless path is expected; do not follow redirects (`curl -L`) when asserting
  the status.

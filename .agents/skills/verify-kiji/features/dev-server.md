# Dev server live reload

`dotnet watch` in a site project starts the development server, which renders pages on
request and reloads the browser when content or components change.

## Sub-features

- `dev-start` serves the site after `dotnet watch` reports `Dev server started`.
- `dev-content-edit` shows a Markdown edit on the next request after a short debounce.
- `dev-content-restore` drops the edit after the file is restored.
- `dev-livereload` injects the live-reload script into served pages.

## How to get to it (user POV)

- Run `dotnet watch` in the site project and open `http://localhost:8080`.
- Edit a file under `content/` while the server runs.

## Driving it with dotnet and the VerifySite helpers

Preconditions:

- Baseline preconditions from the README.
- `dotnet pwsh tests/VerifySite/dev-server.ps1 start docs http://127.0.0.1:8090` printed
  `ready`, and `doctor` printed `healthy`.

- **Serve.** Run `curl -s -o /dev/null -w '%{http_code}' http://127.0.0.1:8090/docs/routing/`.
  It prints `200`.
- **Live-reload script.** Run
  `curl -s http://127.0.0.1:8090/docs/routing/ | grep -o "livereload[^\"']*"`. It prints
  `livereload.js`.
- **Edit content.** Copy `docs/content/routing/index.md` to `artifacts/verify/<run>/`, append
  `<marker>`, and poll once a second with
  `curl -s http://127.0.0.1:8090/docs/routing/ | grep -c <marker>`. It prints 1 within about
  2 s.
- **Restore.** Copy the saved file back and poll the same command. It prints 0 within about
  2 s.
- **Proof.** Save each poll's output and timing to `artifacts/verify/<run>/dev-edit.txt`, and
  take a screenshot with `node tests/VerifySite/screenshot.mjs` while the marker shows.

## Gotchas

- Edit-to-visible time includes a 250 ms debounce. Poll for the marker; never sleep a fixed
  time and assert once.
- `doctor` fails when the log contains `error`. A compile error you introduce on purpose makes
  doctor fail; stop and start again after reverting it.
- The first request after start can be slower while content warms in the background.

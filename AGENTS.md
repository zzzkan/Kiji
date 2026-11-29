# Kiji

A .NET static site generator: Razor components rendered with Blazor's HtmlRenderer.

## Working here

- Pass no extra flags to `dotnet test`: they reach Microsoft.Testing.Platform. Run it from a
  test project to select that level.
- Scripts are PowerShell run with `dotnet tool restore` once, then `dotnet pwsh <script>.ps1`.
- Outside the C# that KR0004 checks, omit comments the code makes redundant. Keep only a fact
  the code cannot state and no check enforces, such as a security invariant or an external
  constraint, and directives that tools consume.
- `docs/` and the package consumer fixture are author-style usage examples (.razor files, the
  Razor SDK) outside the repository checks. Docs references the local Kiji project, so it runs
  IL; ReadyToRun and restore behavior need a consumer of the packed package.
- A test belongs to the lowest project it can reference. Library tests do not pack or build
  consumers; `tests/Kiji.PackageTests` does, serially (see its README).
- Tests must catch realistic regressions, not repeat library guarantees or what compilation
  and pack already check. Experiments and reports go in the ignored `artifacts/`.

## Design

- Author-facing behavior and its limits are specified in `docs/content`; change the code, its
  tests and that page together.
- Follow the .NET host builder shape: CreateBuilder -> builder.Services/Add*/Use* -> Build
  -> RunAsync. StaticSite.CreateBuilder returns HostApplicationBuilder; Kiji registrations are
  IHostApplicationBuilder extensions stored in DI. Add* adds, Use* sets a single value. Build
  only composes: content loads, options are validated and publish or serve start (as hosted
  services after ApplicationStarted) when the site runs.
- Prefer conventions to flags. Kiji adds no command-line options: watch serves, publish
  generates, clean removes the caches and staging directory. Configuration stays
  project-local; publish's environment name, from DOTNET_ENVIRONMENT, is the one
  machine-dependent input.
- Publish logs with the standard console formatter; MSBuild receives every line as a
  high-importance message and ignores its error/warning format. Only the exit code fails a
  publish: failed or canceled runs make RunAsync throw from the hosted service's StopAsync
  (avoiding duplicate host logs).
- Dev and publish share SiteEngine.RenderPageAsync. Never emit stale output.

## Skills

Read the skill before working in its area:

- `.agents/skills/correct`: a correction, a repeated mistake or a rule change.
- `.agents/skills/verify-site`: before calling a user-visible change done.
- `.agents/skills/measure-performance`: hot-path changes and performance claims.
- `.agents/contracts/incremental-build.md`: new build inputs/outputs or reuse changes.

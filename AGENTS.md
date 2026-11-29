# Kiji

A .NET static site generator: Razor components rendered with Blazor's HtmlRenderer. Site
authors are its users; `docs/content` specifies what they can rely on.

## Rules live in checks

A rule belongs, in order, in one owner for the data, a type, a project boundary, a banned API
or KR analyzer, then a test. This file, the skills and `.agents/contracts` hold only
procedures and the judgment no check can make. When you are corrected, or a rule written here
was broken, run `correct`.

## Route the task

| Task | Skill |
| --- | --- |
| Output or behavior differs from what docs/content promises | `bug` |
| New or changed author-facing behavior or public API | `change` |
| Same behavior, new structure | `refactor` |
| Speed, or any performance number | `measure` |
| A diff to review, your own before a pull request included | `review` |
| A correction, a repeated mistake, or lessons from a long task | `correct` |
| docs/content, contracts or skills may have drifted | `audit` |

Before touching reuse, caching, outputs or anything a page reads, read
`.agents/contracts/incremental-build.md`; before touching publish startup, read
`.agents/contracts/cold-publish.md`.

## Done

- Evidence comes from running the real thing: tests, `verify-site`, `measure`. Label each
  claim in replies and pull requests as run (with the command and its output), inferred, or
  unverified. Never hand the reader a check you could have run.
- Code, its tests and its docs/content page change together.
- Never emit stale output: ambiguous incremental state renders.

## Judgment

- A question an experiment can settle gets the experiment, in the ignored `artifacts/`,
  before anyone is asked. Ask only for product and preference calls.
- A test must fail when the behavior it covers breaks and keep passing when only internals
  change. Do not repeat library guarantees or what compilation and pack already check.
- Subtract before adding: delete what a change makes dead, and give each new option, API or
  layer an author who cannot do without it. Say no when something does not earn its place.
- Prefer conventions to flags.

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

## Design

- Follow the .NET host builder shape: CreateBuilder -> builder.Services/Add*/Use* -> Build
  -> RunAsync. StaticSite.CreateBuilder returns HostApplicationBuilder; Kiji registrations are
  IHostApplicationBuilder extensions stored in DI. Add* adds, Use* sets a single value. Build
  only composes: content loads, options are validated and publish or serve start (as hosted
  services after ApplicationStarted) when the site runs.
- Kiji adds no command-line options: watch serves, publish generates, clean removes the
  caches and staging directory. Configuration stays project-local; publish's environment
  name, from DOTNET_ENVIRONMENT, is the one machine-dependent input.
- Publish logs with the standard console formatter; MSBuild receives every line as a
  high-importance message and ignores its error/warning format. Only the exit code fails a
  publish: failed or canceled runs make RunAsync throw from the hosted service's StopAsync
  (avoiding duplicate host logs).
- Dev and publish share SiteEngine.RenderPageAsync.

# Kiji

A .NET static site generator: Razor components rendered with Blazor's HtmlRenderer. Site
authors are its users; `docs/content` specifies what they can rely on.

## Route the task

| Task | Skill |
| --- | --- |
| Output or behavior differs from what docs/content promises | `bug` |
| New or changed author-facing behavior or public API | `change` |
| Same behavior, new structure | `refactor` |
| Speed, or any performance number | `measure` |
| A diff to review, your own before a pull request included | `review` |
| An input space or an ordering, lease or interruption example tests cannot reach, or code a TLA+ model covers | `model` |
| A correction, a broken rule, or lessons from a long task | `correct` |
| docs/content, contracts or skills may have drifted | `audit` |

Read `.agents/contracts/incremental-build.md` before touching reuse, caching or anything a
page reads, and `.agents/contracts/cold-publish.md` before touching publish startup.

## Done

- Evidence comes from running the real thing. Label each claim in replies and pull requests
  as run (command and output), inferred, or unverified.
- Code, its tests and its docs/content page change together.
- Never emit stale output: ambiguous incremental state renders.

## Judgment

- Rules belong in checks; this file and `.agents/` hold only what no check can decide.
- Settle what an experiment can settle in `artifacts/` before asking; ask only for product
  calls.
- A test must fail when its behavior breaks and pass when only internals change. Do not
  retest library guarantees or what compilation and pack check.
- Prefer conventions to flags. A new option, API or layer needs an author who cannot do
  without it.

## Working here

- Pass no extra flags to `dotnet test`: they reach Microsoft.Testing.Platform. Run it from a
  test project to select that level.
- Scripts are PowerShell run with `dotnet tool restore` once, then `dotnet pwsh <script>.ps1`.
  TLA+ specs are the exception: `java specs/Check.java` with JDK 17 or later and mise, which
  fetches the pinned tla2tools.jar (or set `TLA2TOOLS` to that jar).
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

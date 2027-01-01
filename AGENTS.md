# Kiji

A .NET static site generator: Razor components rendered with Blazor's HtmlRenderer. Site
authors are its users; `docs/content` specifies what they can rely on.

The `Incremental*Tests` classes in `tests/Kiji.Tests` specify what an incremental build may
reuse; read them before touching reuse, caching or anything a page reads.

## Rules

- Code, its tests and its docs/content page change together. Verify by running the real
  thing (tests, a published or served site) and say what was left unverified.
- Never emit stale output: ambiguous incremental state renders. A change to what pages read,
  reuse or caching adds its edit kind to `IncrementalEquivalenceTests`.
- Structure before prose. Make a mistake impossible rather than documenting it: a single
  owner for the data, a type that rules out the invalid value, a project boundary, a banned
  API (`src/BannedSymbols.txt`, `tests/BannedSymbols.txt`), an analyzer rule made an error in
  `.editorconfig`, an MSBuild check in `Directory.Build.targets`, an analyzer in
  `tools/Kiji.Analyzers`, then a test. This file holds only what no check can decide.
- No comments by default. Outside the C# that KR0004 checks, omit comments the code makes
  redundant. Keep only a fact the code cannot state and no check enforces, such as a security
  invariant or an external constraint, and directives that tools consume.
- Prefer deletion and fewer layers. Delete what a change makes dead, and migrate every
  internal caller and delete the old API in the same change. A public break needs an entry in
  `src/Kiji/CompatibilitySuppressions.xml` and the pull request's Compatibility section.
- Prefer conventions to flags. A new option, API or layer needs an author who cannot do
  without it.
- A test must fail when its behavior breaks and pass when only internals change. Do not
  retest library guarantees or what compilation and pack check. A bug fix starts from a
  failing test.

## Working here

- Pass no extra flags to `dotnet test`: they reach Microsoft.Testing.Platform. Run it from a
  test project to select that level.
- A test belongs to the lowest project it can reference. Library tests do not pack or build
  consumers; `tests/Kiji.PackageTests` does, serially (see its README).
- Scripts are PowerShell run with `dotnet tool restore` once, then `dotnet pwsh <script>.ps1`.
  TLA+ specs are the exception; see `.agents/skills/verify-protocols/SKILL.md`.
- `docs/` and the package consumer fixture are author-style usage examples (.razor files, the
  Razor SDK) outside the repository checks. Docs references the local Kiji project, so it runs
  IL; ReadyToRun and restore behavior need a consumer of the packed package.
- Driving a real site: `.agents/skills/verify-kiji/SKILL.md`. Performance numbers:
  `benchmarks/README.md`.

## Design

- Follow the .NET host builder shape: CreateBuilder -> builder.Services/Add*/Use* -> Build
  -> RunAsync. StaticSite.CreateBuilder returns HostApplicationBuilder; Kiji registrations are
  HostApplicationBuilder extensions that return it, stored in DI. Add* adds, Use* sets a
  single value. Build only composes: content loads, options are validated and publish or
  serve start (as hosted services after ApplicationStarted) when the site runs.
- Kiji adds no command-line options: watch serves, publish generates, clean removes the
  caches. Configuration stays project-local; publish's environment name, from
  DOTNET_ENVIRONMENT, is the one machine-dependent input.
- Publish logs with the standard console formatter; MSBuild receives every line as a
  high-importance message, which a terminal hides, and ignores its error/warning format.
  Kiji.targets repeats what an author must see from files under obj: the unhandled exception
  as error KIJI1009, exceptions caught by an ErrorBoundary as warning KIJI1010, which
  -warnaserror does not turn into an error. The exit code fails a publish: failed or
  canceled runs make RunAsync throw from the hosted service's StopAsync (avoiding duplicate
  host logs). So does a site that exits with 0 before a publish completes, as error KIJI1002:
  Kiji.targets creates the failure file, and only a completed publish deletes it.
- Dev and publish share SiteEngine.RenderPageAsync.

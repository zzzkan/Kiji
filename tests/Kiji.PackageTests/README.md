# Package tests

Run `dotnet test -c Release` here for package tests, or at the repository root
for every test project. The `*.Tests` projects check library behavior without building
consumer projects. `Kiji.PackageTests` checks the NuGet package through `dotnet`
and HTTP. CI packs Kiji and the six runtime packages once on Linux. Independent jobs test those same packages on Windows, Linux and macOS for pushes and pull requests
to `main`, with the .NET 10 and .NET 11 SDKs in parallel. The watch scenario is skipped on macOS:
on GitHub's runners it stopped the whole runner after `dotnet watch` reported
the compilation error, for a reason not yet found. Run it locally on macOS to
investigate; `KIJI_TEST_TRACE` shows the last step reached.

| Scenario | What it checks | Why a package test? |
| --- | --- | --- |
| SDK default destination | Publishing without `-o` writes to the SDK's publish directory with ReadyToRun images, published images and no symbols, gives every Kiji assembly the version of the package, and restores no SkiaSharp package for a runtime with its own runtime package; a portable build fails with KIJI1007, and the plain SDK or disabled static web assets fail with KIJI1003 | Checks the shipped MSBuild targets, runtime graph and runtime packages. |
| Site that references SkiaSharp | A site's own SkiaSharp replaces the runtime package's, and its native library does where SkiaSharp brings one; an older SkiaSharp, or a newer one without its native library, fails with KIJI1008 | Selecting between the runtime package's and a site's assets happens only in a real restore and build. |
| Publish, edit, clean | Razor/Markdown/images, library assets, updated output, service-worker hashes, uncompressed default and opt-in compressed HTML, compressed files kept while unchanged, also after publishing to another directory, a damaged compressed file rebuilt, removal of stray files and of outputs no longer published, refusal of an output directory containing `.git`, boundary warnings, logs that never fail a publish, and regeneration after clean | Exercises the shipped MSBuild targets, console output and native dependencies in a real consumer. |
| Republish beside a hard-linked backup | Compressed files, the service worker and its manifest are replaced rather than written into, also when they are read-only, so the backup keeps its content and permissions | The shipped MSBuild targets write these files after the site's process ends. |
| Failure reasons in a terminal | With only errors and warnings shown, as in a terminal, a failed publish shows its exception, an exception caught by an error boundary is a warning that names the page, also with `-warnaserror`, and an exception before Kiji starts points to `-v d` | The messages come from the shipped MSBuild targets. |
| Site that does not complete a publish | A publish of an unchanged site succeeds; a site that exits with code 0 without running, or that ignores a failure, fails with KIJI1002, also when the output directory holds an earlier publish or `obj/` was cleaned meanwhile | The shipped MSBuild targets detect it after the site's process ends. |
| Watch and reload (Razor/Web SDKs) | Markdown edits, additions and deletions under Kiji's default `content/**` exclusion update article lists/routes; JS, Razor, scoped CSS and referenced-library CSS edits and new library assets reach the browser with one reload; Razor compilation errors appear on open and newly opened same-origin pages and clear with one reload after the fix; default Host/Origin restrictions block foreign/opaque origins and rebinding hosts | Requires the SDK's `dotnet watch` integration and generated asset manifests; content outside the SDK's items must still reload exactly once. Compilation errors rely on an undocumented `dotnet watch` protocol that SDK updates can change. |
| Portable cache across checkouts | A copied `.kiji` cache renders no pages in another checkout and revision and publishes identical files; CSS-only edits render nothing, Razor edits render every page, and an edit in a referenced project re-renders its pages | Cache reuse depends on the compiler's deterministic output and Kiji's `PathMap`, which only a real build of a consumer shows. |
| Translation and runtime setting edits | An edited translation in a referenced project and an edited `runtimeconfig.template.json` each render every page again; an unchanged publish renders none | Satellite assemblies and the runtime configuration of the publish process come from a real build. |
| Culture of the site | On a system set to German, pages use the invariant culture, or the cultures that `Program.cs` sets | `StaticSite.CreateBuilder` sets the culture of its whole process, which tests in one process cannot share. |
| Portable cache across CI clones | With `ContinuousIntegrationBuild`, a git clone reuses the cache; a repository-wide `PathMap` and a moved project render again instead of reusing stale source paths | Exercises the SDK's source-root mapping together with Kiji's. |
| Build modes | Release build, publish and `publish --no-build` keep one assembly identity without symbols; Debug keeps symbols and real paths; libraries and test projects that reference Kiji keep the SDK defaults | Checks the shipped MSBuild properties. |
| Razor class library package | A library consumed as a NuGet package publishes its assets and scoped CSS under `_content/{PackageId}/` | Package-provided static web assets come from the SDK's package manifests. |
| Site without its own assets (Razor/Web SDKs) | A site with no `wwwroot` or scoped CSS publishes its pages, uncompressed even with the Web SDK | Covers absent asset manifests and Kiji's compression default. |
| Unsupported target framework | Restoring Kiji for `net9.0` fails with NU1202, which names `net10.0` | NuGet decides from the files of the real package. |
| Site targeting an older .NET | With the .NET 10 runtime installed, a `net10.0` site runs on it; with only the consumer SDK's runtime, the site publishes and is served on that one and the cache from .NET 10 is not reused; a project's own `RollForward` is kept | The .NET host selects the runtime from the files a real build writes. |
| Runtime selection in the template | With the targeted runtime installed, a site whose `runtimeconfig.template.json`, or the file `UserRuntimeConfig` names, selects the runtime publishes and is served; its `rollForward` wins over Kiji's default | The host rejects or misreads a configuration that combines both, and the .NET 10 and 11 SDKs write it differently. |
| Windows cleanup | Cleanup waits for a held file lock to be released | Covers the workspace cleanup used after stopping the consumer's process tree. |

The SDK reuses a compressed file only when it is strictly newer than its input.
The service worker and its manifest are generated immediately before compression,
so their timestamps can tie with those of their compressed copies. The publish
scenario backdates both inputs before testing reuse.

`PackageFixture` packs Kiji once (or uses `KIJI_TEST_PACKAGE` from CI), prepares
the consumer and cleans up. The consumer uses, and targets, the SDK that
`artifacts/package-tests/global.json` selects; without that file it uses the repository SDK.
`dotnet pwsh tests/Kiji.PackageTests/Invoke-PackageScenarios.ps1 -Sdk 11.0.100` writes that
file and runs the tests as CI does. The scenario for a site targeting an older .NET needs
such a newer SDK and is skipped without one. The tests themselves need .NET 10, so that
scenario copies the consumer SDK and its runtimes to a root of their own and runs the site's
commands from there. It publishes on every system, because the host and the SDK's file layout
differ between them, and serves on Linux and Windows only, for the macOS reason above. `Fixture/` holds its source template.
`RunningCommand` runs `dotnet` (and `git`), includes a bounded log tail in failures and
stops the processes it started. Its waits are bounded: a process that outlives
the command and keeps its output open is noted in the log tail, never awaited.
`ScenarioWatchdog` writes each scenario and command to the file named by
`KIJI_TEST_TRACE`, which CI follows, and ends a run that exceeds nine minutes, before CI's ten-minute step timeout,
with the running commands' output and the process list.

All scenarios run serially in `artifacts/package-tests/work`. A file lock also
prevents separate test runs from using it at the same time. Work, the local feed
and the private Kiji package are removed after success or failure; the next run
cleans up an interrupted run. The fixture leaves its lock file and preserves any SDK selection in `global.json`.
On Windows, cleanup clears read-only attributes (git writes its objects read-only) and retries access-denied, sharing/lock violations and
directory-not-empty errors for up to ten seconds: waiting for the `dotnet`
parent to exit does not guarantee its children have released their executables.
Persistent failures still fail the test with the deletion exception.

SkiaSharp and other dependencies use the shared NuGet global cache. Only Kiji is
installed privately so the selected package is tested even if another copy of
the same version is cached. CopyLocal requests hard links where available;
ordinary copies are allowed and are removed with the workspace. CI puts the
shared cache on the checkout volume to allow hard links. Cleanup never clears
the shared cache.

Add detailed behavior tests to the library test projects; extend these scenarios only for
regressions that require the package or SDK boundary.

---
name: measure
description: Measure Kiji build performance, make it faster, and vet every number before it is reported. Use when changing anything on the build or dev server hot path, when asked to make something faster, or before writing any performance number into prose, a commit or a pull request.
---

The cold publish path and the optimizations already measured and rejected are in
`.agents/contracts/cold-publish.md`; read it before changing that path.

## Make it faster

1. Before running anything, write the claim you expect to ship ("a 1000-page OneEdited
   publish is 20% faster"), the result that would change your decision, and the run-to-run
   spread you expect. Stop when the spread is larger than the effect.
2. Measure the baseline (below) and name what bounds it from a profile or phase timings
   taken in a run you do not report. A guess from reading the code is not a limiter.
3. Try changes in this order and stop at the first that meets the target: do not do the
   work, do it once, do less of it, do it later, do it while nothing waits, do it
   concurrently, do it cheaper.
4. One change, one measurement, keep or revert. Revert a change that does not move the
   number past the spread, even if it "might help"; keep a simplification that holds it.
   Record each attempt, kept or reverted, in `artifacts/`; a rejection worth keeping goes in
   the contract or as a ban reason in `src/BannedSymbols.txt`.

## Choose the measurement

| Harness | Use for |
| --- | --- |
| BenchmarkDotNet (`benchmarks/Kiji.Benchmarks`) | Implementation comparisons. `SiteBuildBenchmarks` is the authoritative whole-build result (200/1000 pages; Full, NoChange, CacheOnly, OneEdited, CodeChanged). `ImageProcessingBenchmarks` and `ContentLoadBenchmarks` isolate images and content loading. |
| `benchmarks/Kiji.SyntheticSite --phases` | Attributing time to build phases with saved binaries. Its absolute times are not comparable with BDN. |
| `scripts/Measure-ColdPublish.ps1` | What a user's `dotnet publish` runs. Most of that time is first use of code, which the warm, repeated builds above do not show. |
| `scripts/Measure-Publish.ps1` | Whole-publish regressions through real Razor SDK consumers, including SDK work outside Kiji. |
| `scripts/Measure-DevServer.ps1` | Dev server startup, first response and edit-to-reload. |

```pwsh
dotnet run -c Release --project benchmarks/Kiji.Benchmarks -- --filter "*SiteBuildBenchmarks*"
dotnet run -c Release --project benchmarks/Kiji.SyntheticSite -- --pages 1000 --runs 5 --full --phases --root <dir> --out <json>
dotnet pwsh .agents/skills/measure/scripts/Measure-ColdPublish.ps1 -Baseline <revision> -Work <new directory> [-Phases]
dotnet pwsh .agents/skills/measure/scripts/Measure-Publish.ps1 -BaselinePackage <nupkg> -CandidatePackage <nupkg> -CorpusWriter <saved Kiji.SyntheticSite.dll>
dotnet pwsh .agents/skills/measure/scripts/Measure-DevServer.ps1 -BaselinePackage <nupkg> -CandidatePackage <nupkg> -CorpusWriter <saved Kiji.SyntheticSite.dll> -OutputDirectory <new directory>
```

Keep maintained benchmarks on current production paths; temporary comparisons and rejected
experiments go in `artifacts/`. `.github/workflows/benchmarks.yml` runs weekly and on demand, and
also runs the three scripts on a 20-page site so they keep working; there is no automatic
performance gate.

## Comparing builds

- The baseline is saved Release binaries or packages from the actual starting state,
  including uncommitted changes. A project reference to the working tree is not a baseline;
  for BDN, load both versions through equivalent AssemblyLoadContexts.
- Use one corpus (`--root`) for both. The SyntheticSite definition is frozen; integration
  fixtures belong in tests.
- SyntheticSite has no warmup: discard run 1 of each invocation, and extend warmup equally if
  times keep falling. Without `--full`, runs after the first are no-change builds; `--full`
  clears `.kiji` each run; `--images` adds a cover every tenth post.
- Phase names with a dot are nested inside their parent: sum only names without one. The
  remainder includes site construction.
- Output must stay identical; do not normalize differences unless the task allows it.

## Cold publish

- Compare packages packed with the default `KijiReadyToRun`, with the `Kiji.Runtime.*`
  packages in the same feed: a package consumer runs ReadyToRun images, a project reference
  runs IL, and the two are not comparable.
- Report two states. Fresh: no `.kiji`, staged `site` or `publish.jitprofile*`, as in a clean
  checkout. Profiled: remove only `.kiji/cache` and the staged `site`, and discard the first
  two runs, which record the profile.
- `-Phases` adds a startup hook that itself costs time: use it to attribute, not for headline
  numbers. To measure Windows and macOS, push a branch with a temporary CI step.
- File systems differ far more than Kiji's own time: compare processor time on a memory file
  system and repeat on a disk for writes.
- By hand, time the command `KijiGenerateSite` runs:
  `dotnet exec --runtimeconfig obj/Release/net10.0/<rid>/kiji/publish.runtimeconfig.json bin/Release/net10.0/<rid>/<Site>.dll`.

## Vet the number

Answer each from a run, not from the code:

1. **What bounds it?** Name the resource or code path. A change that did not move the number
   is explained by the limiter; find it before calling the change useless.
2. **Were both sides tuned alike?** Release builds, the same packages, the same caches,
   corpus and machine load. Interleave the sides (A, B, A, B) so warmup and drift favor
   neither, and check `uptime` first.
3. **Does it break a limit?** Removing a phase that takes 10% of a publish can make it at most
   about 11% faster. A result past a limit measured a cache, a no-op or a bug.
4. **Did it fail?** Count errors and check that the output is correct, not only present.
5. **Does it reproduce?** At least 5 runs per side; report the median and range. A gap inside
   the run-to-run range is no measurable difference.
6. **Does it matter?** Next to a micro result, give the end-to-end publish or reload time and
   the micro result's share of it.
7. **Did the work happen?** Confirm the timed region rendered the pages, wrote the files and
   hit the code you changed: the `Generated N pages` line and identical output are evidence.

## Report

Lead with the verdict: faster, slower, no measurable difference, or inconclusive. Give the
number with its unit, the run count, the range and the limiter ("OneEdited 1000 pages
412 ms to 351 ms, median of 7 per side, range 344 to 360 ms, bound by Markdown rendering").
The verdict is inconclusive when the limiter is unknown, a side ran untuned, or questions 4
and 7 went unchecked; say which. A pull request carries one primary number and links the runs.

## Reading Measure-Publish results

- ManifestRemoved (only `.kiji/cache/manifest.json` deleted) replaces the older ForceRender;
  re-run both packages under it to compare with a ForceRender baseline.
- PublishOutputRemoved removes only `dist` and is not Kiji's CacheOnly scenario.
- Fresh restores outside timing with warm OS and NuGet caches; it is not a cold machine.
- MSBuild categories are exclusive wall time and add up to the mean publish time; do not add
  inclusive task/target totals or dotted Kiji phases to them, and do not subtract the
  measured instrumentation overhead from phase timings.
- Unexpected compiler invocations mean unwanted recompilation; diagnose with a separate
  build instead of changing consumer settings.
- Older packages compress by default and current ones opt in: set the same
  `CompressionEnabled` in both property sets. The changed default is not an optimization.
  `AllowCompressionDifferences` and `AllowNewFingerprintAliases` are only for deliberate
  representation changes against versions without them.

## Reading Measure-DevServer results

Kiji warms its content snapshot in the background, so first-request time depends on when the
request arrives: do not add independent medians of startup and first response. Edit-to-visible
time includes the 250 ms debounce and measures HTTP completion, not browser paint. Do not
infer a slowdown from percentages on submillisecond requests.

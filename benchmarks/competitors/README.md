# Competitor comparison

`Measure-Competitors.ps1` times Kiji, BlazorStatic, Douze and the generators Douze compares
itself with (Hugo, Eleventy, Astro, Jekyll) on one machine, one disk and one corpus. It
installs pinned versions, writes each site, runs the generators interleaved and checks every
output. The results in `results/` come from the commit named in `results/*-environment.txt`.

```pwsh
dotnet tool restore
sudo apt-get install time
dotnet pwsh benchmarks/competitors/Measure-Competitors.ps1 -Work <directory outside the repository> -Scenario blog
dotnet pwsh benchmarks/competitors/Measure-Competitors.ps1 -Work <same directory> -Scenario docs
dotnet pwsh benchmarks/competitors/Measure-Competitors.ps1 -Work <same directory> -Scenario docs -Sizes 16000 -Append
```

## Scenarios

Both come from Douze's `bench/ssg-comparison` at the pinned commit.

- **blog**: the Markdown samples from `bench-framework-markdown`, with a home page, an archive,
  tag and about pages, previous and next links, an RSS feed and a sitemap. Every post page
  must exist.
- **docs**: generated pages of about 8 KB with code fences in seven languages, a sidebar from
  JSON and a table of contents. Every page must contain highlighted tokens and an `id` on
  each `h2`.

Each generator uses its own highlighter, as in Douze's harness: Chroma (Hugo), Prism
(Eleventy), Shiki (Astro), Rouge (Jekyll), and Tint 0.3.0 for Douze, Kiji and BlazorStatic.
Kiji and BlazorStatic call Tint through the Markdig extension in `sites/TintHighlighting.cs`.

## Variants

A generator is timed from process start to exit. CPU and peak RSS come from GNU time and
cover only the timed process and its children, so the MSBuild nodes and the compiler server
are missing from the CPU of a `dotnet publish` or `dotnet run`.

| Variant | Command | State before the run |
| --- | --- | --- |
| `douze` | `douze --no-cache -q` | no output, no cache |
| `douze-warm` | `douze -q` | cache and output from the previous run |
| `hugo`, `eleventy`, `astro`, `jekyll` | the tool's build | no output, no cache |
| `astro-warm`, `jekyll-warm` (docs) | `astro build`, `jekyll build --incremental` | caches and output from the previous run |
| `kiji-gen` | the command `KijiGenerateSite` runs | no `.kiji`, no staged site; built binaries and the recorded JIT profile kept |
| `kiji-warm` | the same | `.kiji` and staged site from the previous run, nothing changed |
| `kiji` | `dotnet publish -c Release -o dist` | as `kiji-gen`; the build is up to date |
| `kiji-compile` | the same | `Program.cs` touched, so the project recompiles |
| `kiji-clean` | the same | no `bin`, `obj`, `.kiji` or `dist`; restore, compile and generation all run |
| `blazorstatic-gen` | `dotnet bin/Release/net10.0/<Site>.dll` | no output; built binaries kept |
| `blazorstatic` | `dotnet run -c Release` | no output; the build is up to date |
| `blazorstatic-compile` | the same | `Program.cs` touched |
| `blazorstatic-clean` | the same | no `bin`, `obj` or output |

The `-gen` variants compare generation alone. The others show what an author waits for,
because both .NET generators run inside a build: Kiji generates during `dotnet publish`, and
BlazorStatic runs the application. The `-clean` variants include restore and compilation from
nothing, so they are the build-inclusive numbers to set against the other generators' cold
runs. The compiler server and the NuGet cache stay warm across runs, as on an author's
machine.

Each size runs one untimed warmup per variant, then five timed rounds. Every round runs all
variants, starting one place later in the list each time. A variant whose output fails
validation is dropped for the remaining rounds and the larger sizes.

## Differences from Douze's harness

- Everything runs natively. Douze's harness uses Docker.
- Ruby is the system 3.3.6, not the pinned 3.4.11.
- Kiji and BlazorStatic highlight with Tint's Dark+ theme; Douze uses `github-dark`. Both
  emit an inline style on every token.
- Kiji is the package packed from the commit under test, consumed from a local feed, so it
  runs ReadyToRun images as an author's site does.
- BlazorStatic keeps its template's `appsettings.json`, which logs ASP.NET Core at Warning.

## Results

Medians of five runs in seconds, on 4 logical processors (Xeon 2.1 GHz) and 15.7 GB. The full
tables, with ranges, CPU and peak RSS, are `results/blog.md` and `results/docs.md`.

Generation alone:

| Scenario | Pages | douze | hugo | eleventy | astro | jekyll | kiji-gen | blazorstatic-gen |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| blog | 1000 | 0.47 | 0.65 | 3.34 | 4.89 | 2.31 | 0.82 | 2.94 |
| blog | 4000 | 1.12 | 1.06 | 12.28 | 11.04 | 5.17 | 1.32 | 13.50 |
| docs | 1000 | 0.80 | 1.57 | 2.91 | 11.56 | 9.39 | 1.34 | 5.61 |
| docs | 4000 | 3.16 | 6.15 | 9.35 | 38.36 | 35.79 | 3.22 | 14.31 |
| docs | 16000 | 11.79 | 24.40 | 42.49 | failed | 146.61 | 9.55 | 42.07 |

Including the build:

| Scenario | Pages | kiji | kiji-compile | kiji-clean | blazorstatic | blazorstatic-compile | blazorstatic-clean |
|---|---:|---:|---:|---:|---:|---:|---:|
| blog | 1000 | 2.89 | 2.78 | 3.25 | 5.48 | 5.80 | 6.24 |
| blog | 4000 | 4.20 | 4.26 | 4.61 | 18.49 | 18.48 | 17.92 |
| docs | 1000 | 3.06 | 3.50 | 3.87 | 8.24 | 8.21 | 8.89 |
| docs | 4000 | 5.76 | 5.82 | 6.43 | 18.41 | 18.87 | 18.55 |
| docs | 16000 | 14.36 | 15.23 | 15.91 | 51.78 | 54.51 | 49.82 |

Nothing changed since the previous run:

| Scenario | Pages | douze-warm | kiji-warm | jekyll-warm | astro-warm |
|---|---:|---:|---:|---:|---:|
| blog | 1000 | 0.10 | 0.31 | | |
| blog | 4000 | 0.30 | 0.62 | | |
| docs | 1000 | 0.08 | 0.33 | 0.60 | 5.29 |
| docs | 4000 | 0.24 | 0.71 | 1.23 | 15.43 |
| docs | 16000 | 1.08 | 2.51 | 4.77 | failed |

Astro 7.4.0 fails at 16,000 docs pages: serializing its content data store exceeds V8's
maximum string length (`Invalid string length`). One `kiji-warm` run at 16,000 pages took
13.8 s with the same CPU as the others (5.0 s), so it waited rather than worked; the
preceding run had just written 16,000 files.

## What bounds the numbers

Measured on the docs site at 16,000 pages, one run each, outside the tables above.

- Kiji's `dotnet publish` adds about 5 s to generation. `-clp:PerformanceSummary` on a
  `kiji` run (16.6 s) showed the generator process at 10.0 s, `KijiGenerateSite` around it at
  10.9 s, and `_CopyResolvedFilesToPublishAlways` at 3.7 s: MSBuild copies every staged page
  into `dist`. With the cache warm the copy still took 2.7 s.
- Highlighting is over half of Kiji's generation CPU. Without the Tint extension, three
  alternating runs used 11.6 to 12.1 s of user CPU against 25.9 to 27.7 s with it, and wall
  time fell by 1.3 to 2.7 s.
- BlazorStatic requests each page from its own Kestrel server one at a time. Its CPU/wall
  stays near 1.3 while Kiji, Douze and Hugo reach 2.6 to 3.8 on four processors.

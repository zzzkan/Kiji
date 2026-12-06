# Competitor comparison

`Measure-Competitors.ps1` times Kiji, BlazorStatic, Douze and the generators Douze compares
itself with (Hugo, Eleventy, Astro, Jekyll) on one machine, one disk and one corpus. It
installs pinned versions, writes each site, runs the generators interleaved and checks every
output. The results in `results/` come from the commit named in `results/*-environment.txt`.

```pwsh
dotnet tool restore
sudo apt-get install time
dotnet pwsh benchmarks/competitors/Measure-Competitors.ps1 -Work <directory outside the repository> -Scenario blog -Sizes 250,500,1000,2000,4000
dotnet pwsh benchmarks/competitors/Measure-Competitors.ps1 -Work <same directory> -Scenario docs -Sizes 250,1000,2000,4000
dotnet pwsh benchmarks/competitors/Measure-Competitors.ps1 -Work <same directory> -Scenario docs -Sizes 8000,16000 -Append
dotnet pwsh benchmarks/competitors/New-Report.ps1
```

`New-Report.ps1` fills the template `report.html` with the result files and writes
`results/report.html`, a Japanese report of the comparison against Hugo, Eleventy, Astro,
Jekyll and BlazorStatic with charts by page count.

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
| `kiji-gen` | the command `KijiGenerateSite` runs, which writes into `dist` | no `.kiji` or `dist`; built binaries and the recorded JIT profile kept |
| `kiji-warm` | the same | `.kiji` and `dist` from the previous run, nothing changed |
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

Medians of five runs in seconds, on 4 logical processors (Xeon 2.3 GHz) and 15.7 GB, with
Kiji at #101, at the sizes measured before 250, 500, 2,000 and 8,000 were added. The full
tables, with every size, ranges, CPU and peak RSS, are `results/blog.md` and
`results/docs.md`.

Generation alone:

| Scenario | Pages | douze | hugo | eleventy | astro | jekyll | kiji-gen | blazorstatic-gen |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| blog | 1000 | 0.34 | 0.52 | 3.03 | 4.35 | 1.77 | 0.70 | 2.39 |
| blog | 4000 | 0.85 | 0.86 | 10.06 | 8.38 | 4.11 | 1.03 | 10.75 |
| docs | 1000 | 0.70 | 1.34 | 2.47 | 9.96 | 8.38 | 1.26 | 5.23 |
| docs | 4000 | 2.62 | 5.60 | 8.69 | 34.20 | 31.24 | 3.52 | 12.94 |
| docs | 16000 | 9.59 | 21.30 | 32.93 | failed | 123.57 | 8.82 | 33.85 |

Including the build:

| Scenario | Pages | kiji | kiji-compile | kiji-clean | blazorstatic | blazorstatic-compile | blazorstatic-clean |
|---|---:|---:|---:|---:|---:|---:|---:|
| blog | 1000 | 2.18 | 2.54 | 2.66 | 5.14 | 5.44 | 5.65 |
| blog | 4000 | 2.70 | 2.95 | 3.16 | 15.78 | 15.35 | 15.06 |
| docs | 1000 | 2.73 | 2.95 | 3.34 | 7.22 | 7.71 | 7.75 |
| docs | 4000 | 5.47 | 5.47 | 5.61 | 16.70 | 17.47 | 17.24 |
| docs | 16000 | 11.91 | 11.96 | 11.66 | 46.48 | 45.64 | 44.63 |

Nothing changed since the previous run:

| Scenario | Pages | douze-warm | kiji-warm | jekyll-warm | astro-warm |
|---|---:|---:|---:|---:|---:|
| blog | 1000 | 0.10 | 0.27 | | |
| blog | 4000 | 0.27 | 0.48 | | |
| docs | 1000 | 0.07 | 0.31 | 0.54 | 4.63 |
| docs | 4000 | 0.21 | 0.63 | 1.13 | 14.76 |
| docs | 16000 | 0.77 | 1.68 | 3.79 | failed |

Astro 7.4.0 fails at 16,000 docs pages: serializing its content data store exceeds V8's
maximum string length (`Invalid string length`).

## What #101 changed

The tables above cannot be set against the previous results, which ran on a 2.1 GHz
processor. To isolate #101, the docs site at 16,000 pages was published with the packages
packed from `fc7e9a9` (before) and `9a01829` (after), five rounds, alternating which ran
first. Both produced 16,000 pages every run.

| Medians (range), seconds | Before | After |
| --- | ---: | ---: |
| `dotnet publish`, no `.kiji` or `dist` | 16.29 (12.26 to 21.62) | 12.85 (9.95 to 14.15) |
| `dotnet publish`, nothing changed | 8.86 (5.94 to 11.37) | 4.18 (3.99 to 4.54) |
| Generator alone, no `.kiji` | 9.95 (8.46 to 12.95) | 10.76 (8.21 to 12.62) |

The fresh publish was faster in all five pairs and the unchanged publish in all five, with
ranges apart. The generator alone shows no measurable difference, and peak RSS stayed near
950 MB in both. Before #101, an unchanged publish still copied all 16,000 staged files into
`dist`. System CPU rose round after round in both packages as the disk fell behind, which is
why the ranges are wide.

## What bounds the numbers

Measured on the docs site at 16,000 pages, outside the tables above.

- Kiji's `dotnet publish` adds about 3 s to generation. `-clp:PerformanceSummary` on one
  fresh publish (11.7 s) showed the generator process at 9.2 s and `KijiGenerateSite` around
  it at 9.9 s, which includes listing `dist` for the SDK. Restore took 0.3 s, and the rest is
  MSBuild itself. No copy step remains.
- Highlighting is over half of Kiji's generation CPU. Without the Tint extension, three
  alternating runs used 9.3 to 10.1 s of user CPU against 21.2 to 24.8 s with it, and wall
  time fell by 2.9 to 5.5 s. Douze highlights with the same Tint version.
- BlazorStatic requests each page from its own Kestrel server one at a time. Its CPU/wall
  stays near 1.3, while at 16,000 docs pages Kiji, Douze and Hugo reach 2.6 to 3.8 on four
  processors.

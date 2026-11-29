# Check the HTML cache publication protocol

When two publishes share a cache and one stops midway, can the next publish open a
`manifest.json` pointing to an incomplete or deleted HTML bundle? This TLA+ model
checks the bundle reference after each step, including when the next publish reuses
HTML and when it only updates output stamps. It also checks whether a subsequent
publish can keep making progress after the interrupted process releases its lease.

## Run locally

From the repository root, with the repository's .NET SDK and Java 21 on your path, run:

```sh
dotnet tool restore
dotnet pwsh tests/CachePublish/Check-CachePublish.ps1
```

The runner downloads the pinned TLA+ tools release and checks its SHA-256 digest.
To use an existing copy, pass `-ToolsJar /path/to/tla2tools.jar`. A successful run
checks every configuration:

| Configuration | Expected result |
| --- | --- |
| `Ordered.cfg` | Every reachable state satisfies the invariants. |
| `EarlyPublish.cfg` | Replacing the manifest while the new bundle is being written exposes a partial bundle. |
| `EarlyCollect.cfg` | Deleting the old bundle before replacing the manifest leaves its current reference dangling. |
| `NoLease.cfg` | Acquiring without the lease lets two attempts write at once, violating `OneWriter`. |
| `RewriteUnchanged.cfg` | Rewriting an unchanged manifest changes its write ID, violating `ReuseKeepsPublication`. |
| `SkipStampWrite.cfg` | Skipping the required metadata write leaves the old manifest write ID, violating `ReuseKeepsPublication`. |
| `LockByExistence.cfg` | Treating a retained lock file as a held lease blocks the next publisher after a crash, violating `RetryCanAdvance`. |

Each violation's shortest trace is drawn as a Mermaid diagram in
`artifacts/models/CachePublish/traces.md`, with the violating state in red and the values each
step changed in bold. CI adds the same diagrams to the job summary.

## Compare the model with the implementation

| Model step | Corresponding operation |
| --- | --- |
| Acquire the cache lease and read the manifest | [SiteEngine](../../src/Kiji.Hosting/SiteEngine.cs) acquires the [exclusive file handle](../../src/Kiji.Core/Incremental/CacheLease.cs) before loading the previous manifest. No other lease holder can change it between those operations. |
| Start and finish the bundle | [IncrementalBuildPlanner.SaveManifest](../../src/Kiji.Core/Generation/IncrementalBuildPlanner.cs) writes a fresh HTML bundle and closes the stream. |
| Replace the manifest | `WriteManifest` calls [ArtifactCache.WriteAtomic](../../src/Kiji.Core/Incremental/ArtifactCache.cs), which moves a temporary file over `manifest.json`. This step commits the new generation. |
| Reuse the bundle | When the options, code dependencies and entries match, `SaveManifest` retains `previous.HtmlFile`. It calls `WriteManifest` only when `_stampsChanged` is true or `OutputStampsValid` is false. |
| Collect and release | `IncrementalBuildPlanner.Collect` keeps the bundle named by the manifest it receives and deletes other bundles one at a time. `SiteEngine` holds the lease until publication exits. |
| Crash and acquire again | Process termination closes the file handle. `CacheLease.AcquireAsync` opens the existing lock file with exclusive sharing. A new caller can then read the surviving manifest. |

Start with one valid published bundle and two attempts. Each may publish a fresh
HTML bundle, reuse the previous bundle with updated stamps, or reuse the entire
manifest. The model represents an atomic manifest write by recording the writing
attempt in `writtenBy`. This distinguishes retaining the manifest from replacing it,
even when both name the same HTML file. The record abstracts the individual stamp
values. Each process can stop at any step while holding the lease. Before the manifest
move the previous bundle must remain usable. After it the newly referenced bundle
must remain usable even if cleanup stops.

`RetryCanAdvance` checks a bounded recovery condition. After one attempt crashes,
the remaining unfinished attempt always has an enabled step other than crashing or
waiting. Every such step moves to a later phase or removes one retired bundle.
Therefore, if a caller starts the retry, gets scheduled, and its I/O completes
without another failure, the retry can finish. The model assumes no time bound and
does not require the host to launch another publish.

Review these action boundaries when changing the corresponding C# methods. TLC explores
the finite protocol under the assumptions of exclusive file locking and atomic
same-directory replacement. OS behavior, power-loss durability, image blobs, stamp
calculation, the site's output directory and unbounded retries are outside the model.
The [incremental build tests](../Kiji.Tests/IncrementalBuildTests.cs) exercise the
implementation's concurrent publishes, cache reuse and recovery on real files.

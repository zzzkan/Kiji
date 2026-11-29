# Check the HTML cache publication protocol

When two publishes share a cache and one stops midway, can the next publish open a
`manifest.json` pointing to an incomplete or deleted HTML bundle? This TLA+ model
checks that the referenced bundle exists and is complete at every reachable step.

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

Each violation's shortest trace is drawn as a Mermaid diagram in
`artifacts/models/CachePublish/traces.md`, with the violating state in red and the values each
step changed in bold. CI adds the same diagrams to the job summary.

## Compare the model with the implementation

| Model step | Corresponding operation |
| --- | --- |
| Acquire the cache lease | [SiteEngine](../../src/Kiji.Hosting/SiteEngine.cs) acquires the [exclusive file handle](../../src/Kiji.Core/Incremental/CacheLease.cs) before loading the previous manifest. |
| Start and finish the bundle | [IncrementalBuildPlanner.SaveManifest](../../src/Kiji.Core/Generation/IncrementalBuildPlanner.cs) writes a fresh HTML bundle and closes the stream. |
| Replace the manifest | `WriteManifest` calls [ArtifactCache.WriteAtomic](../../src/Kiji.Core/Incremental/ArtifactCache.cs), which moves a temporary file over `manifest.json`. This step commits the new generation. |
| Collect and release | `IncrementalBuildPlanner.Collect` deletes old bundles one at a time. `SiteEngine` holds the lease until publication exits. |

Start with one valid published bundle. Each of two attempts can publish once under
a fresh bundle name, or stop while holding the lease. A stopped process releases
its handle and leaves any files already written. This covers a subsequent publisher
acquiring the lease after an interruption, including during collection. Before the
manifest move, the previous bundle must remain usable. After the move, the new
bundle must remain usable even if cleanup stops.

Review these action boundaries when changing the corresponding C# methods. TLC explores
the finite protocol under the assumptions of exclusive file locking and atomic
same-directory replacement. OS behavior, power-loss durability, image blobs, unchanged
builds, the site's output directory and eventual completion are outside the model.
The [incremental build tests](../Kiji.Tests/IncrementalBuildTests.cs) exercise the
implementation's concurrent publishes, cache reuse and recovery on real files.

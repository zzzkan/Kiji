# HTML cache publication

When two publishes share a cache and one stops midway, the next publish must never open a
`manifest.json` that points to an incomplete or deleted HTML bundle, whether it writes a new
bundle, reuses the bundle with new output stamps, or reuses the whole manifest. After a crash
releases the lease, the remaining publish must still be able to advance.

## Protocols

| Protocol | Result |
| --- | --- |
| `Ordered` | Every invariant holds. |
| `EarlyPublish` | Replacing the manifest while the bundle is being written exposes a partial bundle. |
| `EarlyCollect` | Deleting the old bundle before replacing the manifest leaves its reference dangling. |
| `NoLease` | Two attempts write at once. |
| `RewriteUnchanged` | Rewriting an unchanged manifest changes its write ID. |
| `SkipStampWrite` | Changed stamps are not persisted. |
| `LockByExistence` | Treating a leftover lock file as a held lease blocks the next publisher after a crash. |

## Implementation

| Action | Operation |
| --- | --- |
| `Acquire` | [SiteEngine](../../src/Kiji.Hosting/SiteEngine.cs) takes the [exclusive file handle](../../src/Kiji.Core/Incremental/CacheLease.cs) before loading the previous manifest. |
| `BeginBundle`, `FinishBundle` | [IncrementalBuildPlanner.SaveManifest](../../src/Kiji.Core/Generation/IncrementalBuildPlanner.cs) writes a fresh HTML bundle and closes the stream. |
| `ReplaceManifest` | `WriteManifest` calls [ArtifactCache.WriteAtomic](../../src/Kiji.Core/Incremental/ArtifactCache.cs), which moves a temporary file over `manifest.json`. |
| `ReuseBundle` | When options, code dependencies and entries match, `SaveManifest` keeps `previous.HtmlFile` and calls `WriteManifest` only when `_stampsChanged` is true or `OutputStampsValid` is false. |
| `CollectOne`, `Release` | `IncrementalBuildPlanner.Collect` keeps the bundle its manifest names and deletes the others one at a time; `SiteEngine` holds the lease until publication exits. |
| `Crash` | Process termination closes the handle; `CacheLease.AcquireAsync` reopens the existing lock file with exclusive sharing. |

## Assumptions

One valid bundle and two attempts. File locking is exclusive and a same-directory move is
atomic. `writtenBy` stands for the stamp values, so retaining a manifest differs from
rewriting one that names the same bundle. `RetryCanAdvance` asks only that a step is
enabled; scheduling, time bounds and whether the host starts another publish are outside the
model, as are power-loss durability, image blobs and the output directory.

The model abstracts the planner’s choice of pages to reuse. A carried page uses the inputs
observed during planning. Before publication, `VerifyInputs` rechecks file
inputs recorded by pages rendered in this build. An edit to a file used only by a carried
page after planning can therefore first appear in the next publish.

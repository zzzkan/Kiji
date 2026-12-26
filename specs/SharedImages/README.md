# Shared image retention

Two pages can share an immutable image hash. Removing or re-rendering one page must keep every
image the committed manifest references, even if publication stops mid-collection, and a
completed collection must remove every retired image.

## Protocols

| Protocol | Result |
| --- | --- |
| `Ordered` | Every invariant holds. |
| `OnlyFirstPage` | Taking live hashes from one page deletes an image its neighbor still references. |
| `CollectBeforeCommit` | Collecting against the candidate deletes a blob the current manifest names. |
| `SkipCollection` | A successful publish leaves a retired blob. |

## Implementation

| Action | Operation |
| --- | --- |
| `Plan` | [IncrementalBuildPlanner.CreatePlanAsync](../../src/Kiji.Core/Generation/IncrementalBuildPlanner.cs) selects carried pages and [SiteEngine](../../src/Kiji.Hosting/SiteEngine.cs) adds newly rendered ones. |
| `StoreOne` | `IncrementalBuildPlanner.CreatePageEntry` stores each rendered output and [BuildCache.SaveManifest](../../src/Kiji.Core/Incremental/BuildCache.cs) calls [ArtifactCache.EnsureStored](../../src/Kiji.Core/Incremental/ArtifactCache.cs) for every additional output. |
| `Commit` | `SaveManifest` replaces the manifest after every referenced blob exists. |
| `CollectOne`, `Complete` | `BuildCache.Collect` keeps the union of every committed page's outputs; `ArtifactCache.Collect` deletes the rest one at a time. |
| `Stop` | Process termination releases the [cache lease](../../src/Kiji.Core/Incremental/CacheLease.cs); the next publish starts from the persistent manifest and blobs. |

## Assumptions

Two pages start sharing one hash; each publish gives every page one of two hashes or none.
One lease holder, and blob creation and manifest replacement are atomic. Input tracking,
recipe repair, HTML, the output directory and power loss are outside the model.

# Development reloads against active renders

A reload may retire custom images only when no render can still write them.
TLC explores when an old page exits, its shared Markdown render finishes,
and a page starts against the new snapshot, relative to the cleanup interval.

## Protocols

| Protocol | Result |
| --- | --- |
| `Ordered` | Cleanup excludes page and shared Markdown writers. |
| `SkipSharedJoin` | A page exits while shared Markdown is still writing. Waiting only for the page allows cleanup to overlap the shared writer. |
| `AdmitBeforeCleanup` | A request starts rendering against the new snapshot while the previous snapshot's images are being collected. |

## Implementation

| Action | Operation |
| --- | --- |
| `Admit` | [DevServer.HandlePageAsync](../../src/Kiji.Hosting/DevServer.cs) checks the refresh task, selects the snapshot and registers the render under the snapshot lock. |
| `StartShared`, `FinishShared` | [MarkdownContent.CreateSharedRender](../../src/Kiji.Markdown/MarkdownContent.cs) starts work in the same lifetime. [SharedRenderLifetime.RunAsync](../../src/Kiji.Core/Rendering/SharedRenderLifetime.cs) registers the task and removes it on exit. |
| `FinishPage` | The page leaves its registered `RunAsync` scope. Canceling a client's wait can leave its shared Markdown task running. |
| `QueueRefresh`, `StopLifetime` | `DevServer.QueueContentRefresh` publishes the refresh task. `SharedRenderLifetime.DisposeAsync` closes registration and signals cancellation. |
| `InstallSnapshot`, `FinishCleanup` | After pending work joins, `QueueContentRefresh` replaces the lifetime. The refresh task keeps requests waiting through `CollectRetiredImages`. |

## Assumptions

One reload, one page request and one shared render. Each registered render can write the
same custom image throughout its lifetime. Snapshot-lock sections and registration are
atomic. Client-visible retry and HTTP transmission are exercised by
[ContentRefresh_RetriesAnUnsentResponseAgainstTheNewSnapshot](../../tests/Kiji.Tests/SiteCancellationTests.cs)
and [ContentRefresh_DoesNotCancelOrWaitForResponseTransmission](../../tests/Kiji.Tests/DevServerTests.cs).

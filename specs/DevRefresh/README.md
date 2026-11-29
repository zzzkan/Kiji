# Development reloads against active renders

A reload may retire custom images only when no render can still write them. A client still
receiving its response must not hold up the reload once render work is done, and a connected
request whose render was canceled must be able to retry against the new snapshot.

## Protocols

| Protocol | Result |
| --- | --- |
| `Ordered` | Every invariant holds. |
| `SkipSharedJoin` | Joining only the page render leaves a disconnected request's shared Markdown render writing during cleanup. |
| `AdmitBeforeCleanup` | A request renders against the new snapshot before the old snapshot's images are cleaned up. |
| `WaitForSend` | A pending HTTP send blocks installing the new snapshot. |
| `DropRetry` | A connected request ends on lifetime cancellation instead of retrying. |

## Implementation

| Action | Operation |
| --- | --- |
| `Admit` | [DevServer.HandlePageAsync](../../src/Kiji.Hosting/DevServer.cs) checks the refresh task, selects the snapshot and registers its render under the snapshot lock. |
| `StartShared`, `FinishShared` | [MarkdownContent.CreateSharedRender](../../src/Kiji.Markdown/MarkdownContent.cs) starts work in the same lifetime; [SharedRenderLifetime.RunAsync](../../src/Kiji.Core/Rendering/SharedRenderLifetime.cs) registers each task and removes it on exit. |
| `AbortRequest` | Canceling the client's wait lets the page unwind while Markdown continues. |
| `FinishRender`, `FinishSend` | `HandlePageAsync` awaits the registered render, then writes the response outside that lifetime. |
| `QueueRefresh`, `StopLifetime` | `DevServer.QueueContentRefresh` publishes the refresh task; `SharedRenderLifetime.DisposeAsync` closes registration and signals cancellation. |
| `InterruptRender`, `Retry` | The stopping lifetime cancels an unsent, connected request, and `HandlePageAsync` loops back to the refresh gate. |
| `InstallSnapshot`, `FinishCleanup` | After pending work joins, `QueueContentRefresh` replaces the lifetime; requests wait for the refresh task through `CollectRetiredImages`. |

## Assumptions

One reload, one request and one shared render. A registered render may write any custom
image for its whole lifetime. Snapshot-lock sections and registration are atomic. The send and
retry properties ask only that a step is enabled; scheduling fairness, consecutive reloads,
I/O failures and image contents are outside the model.

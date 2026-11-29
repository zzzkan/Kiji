# Check development reloads against active renders

A reload may retire custom images only when no render can still write them. Once
the render work is done, an HTTP client still receiving its response must allow
the reload to proceed. A connected request whose unfinished render was canceled can retry against the refreshed snapshot. TLC checks these properties for one reload, one page
request that can retry, and one shared Markdown render that can outlive that request.

Run from the repository root with Java 21 and the repository's .NET SDK:

```sh
dotnet tool restore
dotnet pwsh tests/DevRefresh/Check-DevRefresh.ps1
```

Pass `-ToolsJar /path/to/tla2tools.jar` to use a local copy of the pinned jar.
Counterexample diagrams are written to `artifacts/models/DevRefresh/traces.md`.

| Configuration | Expected outcome |
| --- | --- |
| `Ordered.cfg` | Cleanup excludes active writers. A pending HTTP send allows the new snapshot to be installed once render work is done. |
| `SkipSharedJoin.cfg` | A client disconnects while Markdown is still rendering. Joining only the top-level page leaves its shared writer active during cleanup. |
| `AdmitBeforeCleanup.cfg` | A request starts writing against the new snapshot before the previous snapshot's images have been cleaned up. |
| `DropRetry.cfg` | Ending a connected request on lifetime cancellation loses its opportunity to retry. |
| `WaitForSend.cfg` | A completed render with a pending HTTP send disables installation of the new snapshot. |

| Model action | Corresponding operation |
| --- | --- |
| `Admit` | [DevServer.HandlePageAsync](../../src/Kiji.Hosting/DevServer.cs) checks the refresh task, selects the snapshot and registers its render while holding the snapshot lock. |
| `StartShared`, `FinishShared` | [MarkdownContent.CreateSharedRender](../../src/Kiji.Markdown/MarkdownContent.cs) starts work with the same lifetime. [SharedRenderLifetime.RunAsync](../../src/Kiji.Core/Rendering/SharedRenderLifetime.cs) registers each task and removes it on exit. |
| `AbortRequest` | Canceling the client's wait on a shared render lets the page unwind while Markdown continues in the background. |
| `FinishRender`, `FinishSend` | `HandlePageAsync` awaits the registered render. It then writes the HTTP response outside that lifetime. |
| `QueueRefresh`, `StopLifetime` | `DevServer.QueueContentRefresh` publishes the refresh task. `SharedRenderLifetime.DisposeAsync` closes registration, snapshots pending work and signals cancellation. |
| `InterruptRender`, `Retry` | A stopping lifetime cancels an unsent, connected request. `HandlePageAsync` loops back to the refresh gate. |
| `InstallSnapshot`, `FinishCleanup` | After the pending work joins, `QueueContentRefresh` invalidates the snapshot and replaces its lifetime. Requests wait for the refresh task through `CollectRetiredImages` and watcher maintenance. |

A render is treated as a potential writer of the same custom image throughout its
registered lifetime. The cleanup interval starts when the new lifetime is installed
and ends when the refresh task completes. Snapshot-lock sections and lifetime
registration are atomic. The enabled-action check for response independence asks
whether installation *can proceed* even if the client stops reading indefinitely.
The retry check similarly tests eligibility after cancellation. Task scheduling fairness, consecutive reloads, I/O failures, routes and the contents
of image files are outside the model. The cancellation and response tests exercise
the corresponding server code. [SiteCancellationTests](../Kiji.Tests/SiteCancellationTests.cs) · [DevServerTests](../Kiji.Tests/DevServerTests.cs)

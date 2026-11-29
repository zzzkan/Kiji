---------------------------- MODULE DevRefresh ----------------------------
CONSTANT Protocol
\* specs/Check.java runs each mutation and requires it to violate the named invariant.
Mutations == [
    SkipSharedJoin     |-> "CleanupExcludesWriters",
    AdmitBeforeCleanup |-> "CleanupExcludesWriters",
    WaitForSend        |-> "RefreshIndependentOfSend",
    DropRetry          |-> "ConnectedRequestCanRetry"
]
ASSUME Protocol \in {"Ordered"} \cup DOMAIN Mutations
VARIABLES refresh, request, sharedWriter

Init ==
    /\ refresh = "old"
    /\ request = "waiting"
    /\ sharedWriter = FALSE

\* DevServer.HandlePageAsync tests _refreshTask and registers RunAsync under the snapshot lock.
Admit ==
    /\ request = "waiting"
    /\ refresh \in {"old", "new"} \/ (Protocol = "AdmitBeforeCleanup" /\ refresh = "cleaning")
    /\ request' = "rendering"
    /\ UNCHANGED <<refresh, sharedWriter>>

\* MarkdownContent.CreateSharedRender registers another task with SharedRenderLifetime.RunAsync.
StartShared ==
    /\ request = "rendering" /\ ~sharedWriter
    /\ refresh \in {"old", "queued", "new"}
    /\ sharedWriter' = TRUE
    /\ UNCHANGED <<refresh, request>>

\* SharedRenderLifetime.RunAsync removes the finished task from its pending set.
FinishShared ==
    /\ sharedWriter
    /\ sharedWriter' = FALSE
    /\ UNCHANGED <<refresh, request>>

\* HandlePageAsync awaits the page render before starting Response.WriteAsync.
FinishRender ==
    /\ request = "rendering" /\ ~sharedWriter
    /\ refresh \in {"old", "queued", "new"}
    /\ request' = "sending"
    /\ UNCHANGED <<refresh, sharedWriter>>

\* Request cancellation can interrupt MarkdownContent's WaitAsync while its shared task continues.
AbortRequest ==
    /\ request \in {"rendering", "interrupted"}
    /\ request' = "done"
    /\ UNCHANGED <<refresh, sharedWriter>>

FinishSend ==
    /\ request = "sending"
    /\ request' = "done"
    /\ UNCHANGED <<refresh, sharedWriter>>

\* QueueContentRefresh installs the refresh task before DisposeAsync starts cancellation.
QueueRefresh ==
    /\ refresh = "old"
    /\ refresh' = "queued"
    /\ UNCHANGED <<request, sharedWriter>>

StopLifetime ==
    /\ refresh = "queued"
    /\ refresh' = "draining"
    /\ UNCHANGED <<request, sharedWriter>>

\* DisposeAsync cancels the old lifetime; the registered page render unwinds.
InterruptRender ==
    /\ refresh = "draining" /\ request = "rendering"
    /\ request' = "interrupted"
    /\ UNCHANGED <<refresh, sharedWriter>>

\* HandlePageAsync catches cancellation of a still-connected, unsent request.
Retry ==
    /\ request = "interrupted"
    /\ request' = IF Protocol = "DropRetry" THEN "done" ELSE "waiting"
    /\ UNCHANGED <<refresh, sharedWriter>>

\* QueueContentRefresh awaits DisposeAsync's join, installs the new lifetime, then collects.
InstallSnapshot ==
    /\ refresh = "draining" /\ request # "rendering"
    /\ ~sharedWriter \/ Protocol = "SkipSharedJoin"
    /\ request # "sending" \/ Protocol # "WaitForSend"
    /\ refresh' = "cleaning"
    /\ UNCHANGED <<request, sharedWriter>>

FinishCleanup ==
    /\ refresh = "cleaning"
    /\ refresh' = "new"
    /\ UNCHANGED <<request, sharedWriter>>

Next ==
    \/ Admit \/ StartShared \/ FinishShared \/ FinishRender \/ AbortRequest \/ FinishSend
    \/ QueueRefresh \/ StopLifetime \/ InterruptRender \/ Retry \/ InstallSnapshot \/ FinishCleanup
    \/ /\ refresh = "new" /\ request = "done" /\ ~sharedWriter
       /\ UNCHANGED <<refresh, request, sharedWriter>>

TypeOK ==
    /\ refresh \in {"old", "queued", "draining", "cleaning", "new"}
    /\ request \in {"waiting", "rendering", "interrupted", "sending", "done"}
    /\ sharedWriter \in BOOLEAN

CleanupExcludesWriters == refresh = "cleaning" => (request # "rendering" /\ ~sharedWriter)
RefreshIndependentOfSend ==
    (refresh = "draining" /\ request = "sending" /\ ~sharedWriter) => ENABLED InstallSnapshot
ConnectedRequestCanRetry ==
    request = "interrupted" => ENABLED (Retry /\ request' = "waiting")
=============================================================================

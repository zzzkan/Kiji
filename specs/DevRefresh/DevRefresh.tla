---------------------------- MODULE DevRefresh ----------------------------
CONSTANT Protocol
\* specs/Check.java runs each mutation and requires it to violate the named invariant.
Mutations == [
    SkipSharedJoin     |-> "CleanupExcludesWriters",
    AdmitBeforeCleanup |-> "CleanupExcludesWriters"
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

\* When a page exits RunAsync it no longer writes. A canceled waiter can leave Markdown running.
FinishPage ==
    /\ request = "rendering"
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

\* QueueContentRefresh awaits DisposeAsync's join, installs the new lifetime, then collects.
InstallSnapshot ==
    /\ refresh = "draining" /\ request # "rendering"
    /\ ~sharedWriter \/ Protocol = "SkipSharedJoin"
    /\ refresh' = "cleaning"
    /\ UNCHANGED <<request, sharedWriter>>

FinishCleanup ==
    /\ refresh = "cleaning"
    /\ refresh' = "new"
    /\ UNCHANGED <<request, sharedWriter>>

Next ==
    \/ Admit \/ StartShared \/ FinishShared \/ FinishPage
    \/ QueueRefresh \/ StopLifetime \/ InstallSnapshot \/ FinishCleanup
    \/ /\ refresh = "new" /\ request = "done" /\ ~sharedWriter
       /\ UNCHANGED <<refresh, request, sharedWriter>>

TypeOK ==
    /\ refresh \in {"old", "queued", "draining", "cleaning", "new"}
    /\ request \in {"waiting", "rendering", "done"}
    /\ sharedWriter \in BOOLEAN

CleanupExcludesWriters == refresh = "cleaning" => (request # "rendering" /\ ~sharedWriter)
=============================================================================

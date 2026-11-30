---------------------------- MODULE CachePublish ----------------------------
\* Two publish attempts share a cache with one initially valid generation.
\* Each attempt also serves as its unique bundle name and manifest write ID.
CONSTANT Protocol
\* specs/Check.java runs each mutation and requires it to violate the named invariant.
Mutations == [
    EarlyPublish     |-> "ManifestPointsToCompleteBundle",
    EarlyCollect     |-> "ManifestPointsToCompleteBundle",
    DiscardPublished |-> "ManifestPointsToCompleteBundle",
    NoLease          |-> "OneWriter",
    RewriteUnchanged |-> "ReuseKeepsPublication",
    SkipStampWrite   |-> "ReuseKeepsPublication",
    LockByExistence  |-> "RetryCanAdvance"
]
ASSUME Protocol \in {"Ordered"} \cup DOMAIN Mutations
VARIABLES stage, bundle, manifest, previous

Attempts == {"a", "b"}
Names == Attempts \cup {"old"}
ReuseStages == {"collectUnchanged", "collectStamps"}
Terminal == {"done", "failed", "crashed"}
Stages == {"pending", "holding", "writing", "ready", "publishedWriting",
           "collecting", "discarded"} \cup ReuseStages \cup Terminal
Contents == {"absent", "partial", "complete"}
ManifestValues == [html : Names, writtenBy : Names]
Active == {p \in Attempts : stage[p] \notin Terminal \cup {"pending"}}

Init ==
    /\ stage = [p \in Attempts |-> "pending"]
    /\ bundle = [g \in Names |-> IF g = "old" THEN "complete" ELSE "absent"]
    /\ manifest = [html |-> "old", writtenBy |-> "old"]
    /\ previous = manifest

\* SiteEngine.PublishAsync reads the previous manifest under CacheLease.
\* The lock file outlives its handle; the mutation treats its existence as a lock.
Acquire(p) ==
    /\ stage[p] = "pending"
    /\ Protocol = "NoLease" \/ Active = {}
    /\ Protocol # "LockByExistence" \/ \A q \in Attempts : stage[q] = "pending"
    /\ stage' = [stage EXCEPT ![p] = "holding"]
    /\ previous' = manifest
    /\ UNCHANGED <<bundle, manifest>>

\* SaveManifest opens a fresh file, writes the page bytes, then closes it.
\* Any interrupted write before the bundle is complete is represented by partial.
BeginBundle(p) ==
    /\ stage[p] = "holding"
    /\ stage' = [stage EXCEPT ![p] = "writing"]
    /\ bundle' = [bundle EXCEPT ![p] = "partial"]
    /\ UNCHANGED <<manifest, previous>>

FinishBundle(p) ==
    /\ IF Protocol = "EarlyPublish"
       THEN /\ stage[p] = "publishedWriting"
            /\ stage' = [stage EXCEPT ![p] = "collecting"]
       ELSE /\ stage[p] = "writing"
            /\ stage' = [stage EXCEPT ![p] = "ready"]
    /\ bundle' = [bundle EXCEPT ![p] = "complete"]
    /\ UNCHANGED <<manifest, previous>>

\* SaveManifest's no-change branch uses previous.HtmlFile. A manifest write
\* here represents persisting refreshed output stamps without writing HTML.
ReuseBundle(p, stampsChanged) ==
    /\ stage[p] = "holding"
    /\ stage' = [stage EXCEPT ![p] = IF stampsChanged THEN "collectStamps" ELSE "collectUnchanged"]
    /\ manifest' = IF (stampsChanged /\ Protocol # "SkipStampWrite")
                      \/ (~stampsChanged /\ Protocol = "RewriteUnchanged")
                   THEN [previous EXCEPT !.writtenBy = p] ELSE previous
    /\ UNCHANGED <<bundle, previous>>

\* Collect takes a manifest argument. A changed build supplies the new bundle;
\* both reuse paths supply the inherited one. A crash can interrupt each delete.
Keep(p) == IF stage[p] \in ReuseStages THEN previous.html ELSE p
OtherBundles(p) == {g \in Names : g # Keep(p) /\ bundle[g] # "absent"}

\* WriteManifest calls ArtifactCache.WriteAtomic. The same-directory move is
\* atomic; interruption before and after it leave different generations visible.
ReplaceManifest(p) ==
    /\ CASE Protocol = "EarlyPublish" -> stage[p] = "writing"
         [] Protocol = "EarlyCollect" -> stage[p] = "ready" /\ OtherBundles(p) = {}
         [] OTHER                     -> stage[p] = "ready"
    /\ manifest' = [html |-> p, writtenBy |-> p]
    /\ stage' = [stage EXCEPT ![p] =
           IF Protocol = "EarlyPublish" THEN "publishedWriting" ELSE "collecting"]
    /\ UNCHANGED <<bundle, previous>>

CollectOne(p) ==
    /\ stage[p] \in ReuseStages \/ IF Protocol = "EarlyCollect" THEN stage[p] = "ready"
                                                               ELSE stage[p] = "collecting"
    /\ \E g \in OtherBundles(p) : bundle' = [bundle EXCEPT ![g] = "absent"]
    /\ UNCHANGED <<stage, manifest, previous>>

Release(p) ==
    /\ \/ stage[p] \in ReuseStages \cup {"collecting"} /\ OtherBundles(p) = {}
          /\ stage' = [stage EXCEPT ![p] = "done"]
       \/ stage[p] = "discarded" /\ stage' = [stage EXCEPT ![p] = "failed"]
    /\ UNCHANGED <<bundle, manifest, previous>>

\* An exception before the manifest names the new bundle deletes it while the
\* attempt still holds the lease; Release then unwinds as a failure.
Discard(p) ==
    /\ \/ stage[p] \in {"writing", "ready"}
       \/ Protocol = "DiscardPublished" /\ stage[p] = "collecting"
    /\ stage' = [stage EXCEPT ![p] = "discarded"]
    /\ bundle' = [bundle EXCEPT ![p] = "absent"]
    /\ UNCHANGED <<manifest, previous>>

\* Process termination releases the lease and preserves the modeled disk state.
Crash(p) ==
    /\ p \in Active
    /\ stage' = [stage EXCEPT ![p] = "crashed"]
    /\ UNCHANGED <<bundle, manifest, previous>>

Advance(p) ==
    \/ Acquire(p) \/ BeginBundle(p) \/ FinishBundle(p) \/ ReplaceManifest(p)
    \/ \E stampsChanged \in BOOLEAN : ReuseBundle(p, stampsChanged)
    \/ CollectOne(p) \/ Discard(p) \/ Release(p)

Finished == \A p \in Attempts : stage[p] \in Terminal
Next ==
    \/ \E p \in Attempts : Advance(p) \/ Crash(p)
    \/ Finished /\ UNCHANGED <<stage, bundle, manifest, previous>>

TypeOK == /\ stage \in [Attempts -> Stages]
          /\ bundle \in [Names -> Contents]
          /\ manifest \in ManifestValues
          /\ previous \in ManifestValues

OneWriter == \A p, q \in Active : p = q
ManifestPointsToCompleteBundle == bundle[manifest.html] = "complete"

ReuseKeepsPublication ==
    \A p \in Attempts :
        /\ stage[p] = "collectUnchanged" => manifest = previous
        /\ stage[p] = "collectStamps" => manifest = [previous EXCEPT !.writtenBy = p]

RetryCanAdvance ==
    \A failed, retry \in Attempts :
        (stage[failed] = "crashed" /\ stage[retry] \notin Terminal) => ENABLED Advance(retry)
=============================================================================

---------------------------- MODULE CachePublish ----------------------------
\* Two changed publishes sharing one cache, starting from a valid old manifest.
\* Each attempt has a fresh HTML bundle name. Only the manifest and HTML
\* bundles survive process termination; stage describes volatile process state.
CONSTANT Protocol
ASSUME Protocol \in {"Ordered", "EarlyPublish", "EarlyCollect", "NoLease"}
VARIABLES stage, bundle, manifest

Attempts == {"a", "b"}
Names == Attempts \cup {"old"}
Stages == {"pending", "holding", "writing", "ready", "publishedWriting",
           "collecting", "done"}
Contents == {"absent", "partial", "complete"}
Active == {p \in Attempts : stage[p] \notin {"pending", "done"}}

Init ==
    /\ stage = [p \in Attempts |-> "pending"]
    /\ bundle = [g \in Names |-> IF g = "old" THEN "complete" ELSE "absent"]
    /\ manifest = "old"

\* SiteEngine.PublishAsync holds CacheLease's exclusive file handle across
\* publication and collection. An attempt waiting for it stays pending.
Acquire(p) ==
    /\ stage[p] = "pending"
    /\ Protocol = "NoLease" \/ Active = {}
    /\ stage' = [stage EXCEPT ![p] = "holding"]
    /\ UNCHANGED <<bundle, manifest>>

\* SaveManifest opens a fresh file, writes the page bytes, then closes it.
\* Any interrupted write before the bundle is complete is represented by partial.
BeginBundle(p) ==
    /\ stage[p] = "holding"
    /\ stage' = [stage EXCEPT ![p] = "writing"]
    /\ bundle' = [bundle EXCEPT ![p] = "partial"]
    /\ UNCHANGED manifest

FinishBundle(p) ==
    /\ IF Protocol = "EarlyPublish"
       THEN /\ stage[p] = "publishedWriting"
            /\ stage' = [stage EXCEPT ![p] = "collecting"]
       ELSE /\ stage[p] = "writing"
            /\ stage' = [stage EXCEPT ![p] = "ready"]
    /\ bundle' = [bundle EXCEPT ![p] = "complete"]
    /\ UNCHANGED manifest

\* Collect takes a manifest argument. It keeps the bundle named by the
\* argument (the candidate p), regardless of what is currently on disk.
OtherBundles(p) == {g \in Names : g # p /\ bundle[g] # "absent"}

\* WriteManifest calls ArtifactCache.WriteAtomic. A same-directory file
\* replacement is one atomic step; a failed attempt can terminate before it.
ReplaceManifest(p) ==
    /\ CASE Protocol = "EarlyPublish" -> stage[p] = "writing"
         [] Protocol = "EarlyCollect" -> stage[p] = "ready" /\ OtherBundles(p) = {}
         [] OTHER                     -> stage[p] = "ready"
    /\ manifest' = p
    /\ stage' = [stage EXCEPT ![p] =
           IF Protocol = "EarlyPublish" THEN "publishedWriting" ELSE "collecting"]
    /\ UNCHANGED bundle

CollectOne(p) ==
    /\ IF Protocol = "EarlyCollect" THEN stage[p] = "ready"
                                   ELSE stage[p] = "collecting"
    /\ \E g \in OtherBundles(p) : bundle' = [bundle EXCEPT ![g] = "absent"]
    /\ UNCHANGED <<stage, manifest>>

Release(p) ==
    /\ stage[p] = "collecting"
    /\ OtherBundles(p) = {}
    /\ stage' = [stage EXCEPT ![p] = "done"]
    /\ UNCHANGED <<bundle, manifest>>

\* Process termination releases the lease and preserves the modeled disk state.
\* Another pending attempt can acquire the lease after this step.
Crash(p) ==
    /\ p \in Active
    /\ stage' = [stage EXCEPT ![p] = "done"]
    /\ UNCHANGED <<bundle, manifest>>

Step(p) == Acquire(p) \/ BeginBundle(p) \/ FinishBundle(p) \/ ReplaceManifest(p)
           \/ CollectOne(p) \/ Release(p) \/ Crash(p)

Finished == \A p \in Attempts : stage[p] = "done"
Next ==
    \/ \E p \in Attempts : Step(p)
    \/ Finished /\ UNCHANGED <<stage, bundle, manifest>>

TypeOK == /\ stage \in [Attempts -> Stages]
          /\ bundle \in [Names -> Contents]
          /\ manifest \in Names

OneWriter == \A p, q \in Active : p = q
ManifestPointsToCompleteBundle == bundle[manifest] = "complete"
=============================================================================

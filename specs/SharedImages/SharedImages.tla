---------------------------- MODULE SharedImages ----------------------------
CONSTANT Protocol
\* specs/Check.java runs each mutation and requires it to violate the named invariant.
Mutations == [
    OnlyFirstPage       |-> "PublishedImagesAvailable",
    CollectBeforeCommit |-> "PublishedImagesAvailable",
    SkipCollection      |-> "RetiredImagesCollected"
]
ASSUME Protocol \in {"Ordered"} \cup DOMAIN Mutations

Pages == {"article", "index"}
Hashes == {"old", "new"}
PageRefs == [Pages -> Hashes \cup {"none"}]
VARIABLES phase, manifest, candidate, blobs

References(pages) == {pages[p] : p \in Pages} \cap Hashes
PublishedImagesAvailable == References(manifest) \subseteq blobs
RetiredImagesCollected == phase = "complete" => blobs = References(manifest)

Init ==
    /\ phase = "idle"
    /\ manifest = [p \in Pages |-> "old"]
    /\ candidate = manifest
    /\ blobs = {"old"}

\* CreatePlanAsync and SiteEngine's page-entry assembly determine the candidate.
\* A carried page keeps its hash; a removed page contributes no reference.
Plan ==
    /\ phase \in {"idle", "complete"}
    /\ candidate' \in PageRefs
    /\ phase' = "storing"
    /\ UNCHANGED <<manifest, blobs>>

\* CreatePageEntry.Store and SaveManifest.EnsureStored leave a complete blob
\* at its hash. Independent stores may land in either order.
StoreOne ==
    /\ phase = "storing"
    /\ \E h \in References(candidate) \ blobs : blobs' = blobs \cup {h}
    /\ UNCHANGED <<phase, manifest, candidate>>

\* SaveManifest switches the committed references once all images are stored.
Commit ==
    /\ phase = "storing"
    /\ References(candidate) \subseteq blobs
    /\ Protocol = "CollectBeforeCommit" => blobs = References(candidate)
    /\ manifest' = candidate
    /\ phase' = "collecting"
    /\ UNCHANGED <<candidate, blobs>>

\* IncrementalBuildPlanner.Collect unions AdditionalOutputs from all pages.
Keep == IF Protocol = "OnlyFirstPage"
        THEN {candidate["article"]} \cap Hashes
        ELSE References(candidate)

\* ArtifactCache.Collect deletes a single unreferenced hash at a time.
CollectOne ==
    /\ IF Protocol = "CollectBeforeCommit"
       THEN phase = "storing" /\ References(candidate) \subseteq blobs
       ELSE phase = "collecting"
    /\ \E h \in blobs \ Keep : blobs' = blobs \ {h}
    /\ UNCHANGED <<phase, manifest, candidate>>

\* A successful SaveManifest returns only after the collector has finished.
Complete ==
    /\ phase = "collecting"
    /\ Protocol = "SkipCollection" \/ blobs \subseteq Keep
    /\ phase' = "complete"
    /\ UNCHANGED <<manifest, candidate, blobs>>

\* A stopped publish releases its lease. Only committed references and blobs
\* are visible to a subsequent publish acquiring the same cache.
Stop ==
    /\ phase \in {"storing", "collecting"}
    /\ phase' = "idle"
    /\ candidate' = manifest
    /\ UNCHANGED <<manifest, blobs>>

Next == Plan \/ StoreOne \/ Commit \/ CollectOne \/ Complete \/ Stop

TypeOK == /\ phase \in {"idle", "storing", "collecting", "complete"}
          /\ manifest \in PageRefs /\ candidate \in PageRefs /\ blobs \subseteq Hashes
=============================================================================

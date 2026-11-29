------------------------------ MODULE PageReuse ------------------------------
CONSTANT Protocol
\* specs/Check.java runs each mutation and requires it to violate the named invariant.
Mutations == [
    IgnoreFingerprint     |-> "PublishedPageMatchesFreshRender",
    AcceptUnknown         |-> "CarriedDependencyIsKnown",
    TrustCachedHtml       |-> "PublishedPageMatchesFreshRender",
    SkipInputVerification |-> "PublishedPageMatchesFreshRender"
]
ASSUME Protocol \in {"Checked"} \cup DOMAIN Mutations

VARIABLES phase, source, kind, loadedHtml, readFingerprint, pageHtml
vars == <<phase, source, kind, loadedHtml, readFingerprint, pageHtml>>
Versions == {"old", "new"}
Fresh(version) == IF version = "old" THEN "old html" ELSE "new html"

PublishedPageMatchesFreshRender == phase = "published" => pageHtml = Fresh(source)
CarriedDependencyIsKnown == phase = "carry" => kind = "file"

\* Begin with a previous successful render of the old input. CreatePlanAsync
\* loads the current inputs, manifest entry and bundle from this checkout.
Init ==
    /\ phase = "plan"
    /\ source \in Versions
    /\ kind \in {"file", "unknown"}
    /\ loadedHtml \in {Fresh("old"), "damaged html", "missing"}
    /\ readFingerprint = "none"
    /\ pageHtml = "none"

\* CanSkipAsync checks the recorded dependency kind and file fingerprint,
\* then verifies available HTML against the digest from the previous render.
CanCarry ==
    /\ IF kind = "file"
          THEN source = "old" \/ Protocol = "IgnoreFingerprint"
          ELSE Protocol = "AcceptUnknown"
    /\ loadedHtml # "missing"
    /\ loadedHtml = Fresh("old") \/ Protocol = "TrustCachedHtml"

Plan ==
    /\ phase = "plan"
    /\ phase' = IF CanCarry THEN "carry" ELSE "render"
    /\ UNCHANGED <<source, kind, loadedHtml, readFingerprint, pageHtml>>

\* SiteEngine takes the carried page entry and its verified HTML into SaveManifest.
PublishCarried ==
    /\ phase = "carry"
    /\ phase' = "published"
    /\ pageHtml' = loadedHtml
    /\ UNCHANGED <<source, kind, loadedHtml, readFingerprint>>

\* RenderPageAsync reads the file, records its fingerprint and renders the page.
Render ==
    /\ phase = "render"
    /\ readFingerprint' = source
    /\ pageHtml' = Fresh(source)
    /\ phase' = "verify"
    /\ UNCHANGED <<source, kind, loadedHtml>>

\* A site author can edit the input after rendering read it and before
\* IncrementalBuildPlanner.VerifyInputs rehashes it.
EditWhileVerifying ==
    /\ phase = "verify"
    /\ source' \in Versions \ {source}
    /\ UNCHANGED <<phase, kind, loadedHtml, readFingerprint, pageHtml>>

\* SiteEngine awaits VerifyInputs before SaveManifest. Represent the check and
\* commit together under the assumption that inputs stay stable after verification.
VerifyAndPublish ==
    /\ phase = "verify"
    /\ phase' = IF readFingerprint = source \/ Protocol = "SkipInputVerification"
                 THEN "published" ELSE "failed"
    /\ UNCHANGED <<source, kind, loadedHtml, readFingerprint, pageHtml>>

Next == Plan \/ PublishCarried \/ Render \/ EditWhileVerifying \/ VerifyAndPublish
        \/ (phase \in {"published", "failed"} /\ UNCHANGED vars)
=============================================================================

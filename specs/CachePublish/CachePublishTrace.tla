-------------------------- MODULE CachePublishTrace --------------------------
\* Replays one recorded C# trace: every event must be an enabled action of the
\* model. specs/Check.java generates TraceData from traces/<scenario>.trace.
EXTENDS CachePublish, TraceData, Naturals, Sequences
VARIABLE consumed

\* Abort is the release of a publish that threw. Unless it discarded its bundle
\* first, it leaves the disk as the model's Crash does.
Event(e) ==
    LET p == e[2] IN
    CASE e[1] = "Acquire"         -> Acquire(p)
      [] e[1] = "BeginBundle"     -> BeginBundle(p)
      [] e[1] = "FinishBundle"    -> FinishBundle(p)
      [] e[1] = "ReplaceManifest" -> ReplaceManifest(p)
      [] e[1] = "DiscardBundle"   -> Discard(p)
      [] e[1] = "ReuseBundle"     -> previous.html = e[3] /\ ReuseBundle(p, e[4])
      [] e[1] = "CollectOne"      -> CollectOne(p) /\ bundle[e[3]] # "absent"
                                                   /\ bundle'[e[3]] = "absent"
      [] e[1] = "Release"         -> stage[p] # "discarded" /\ Release(p)
      [] e[1] = "Abort"           -> IF stage[p] = "discarded" THEN Release(p) ELSE Crash(p)

TraceInit == Init /\ consumed = 0

TraceNext ==
    /\ consumed < Len(Trace)
    /\ Event(Trace[consumed + 1])
    /\ consumed' = consumed + 1

\* specs/Check.java requires this to be violated: TLC reaches it only after
\* matching every event.
Unconsumed == consumed < Len(Trace)
=============================================================================

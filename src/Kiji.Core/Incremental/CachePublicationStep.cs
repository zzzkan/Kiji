namespace Kiji.Incremental;

internal enum CachePublicationStep
{
    Acquire,
    BeginBundle,
    FinishBundle,
    ReplaceManifest,
    DiscardBundle,
    ReuseBundle,
    ReuseBundleWritingStamps,
    CollectOne,
    Release,
}

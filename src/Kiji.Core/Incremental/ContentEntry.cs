namespace Kiji.Incremental;

internal readonly record struct ContentEntry<T>(string Id, T Item, string? Digest, string? ProjectionDigest, string? FrontMatterDigest)
    where T : class;

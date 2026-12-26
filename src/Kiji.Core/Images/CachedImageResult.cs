namespace Kiji.Images;

internal sealed record CachedImageResult(ProcessedImageInfo Info, IReadOnlyList<string> Hashes);

namespace Kiji.Paths;

internal sealed record ResolvedSitePaths
{
    internal string? AssetManifestPath { get; init; }
    internal string? AssetEndpointsPath { get; init; }
    internal string? DerivedOutputsPath { get; init; }
    internal string? RuntimeConfigPath { get; init; }
    internal string? ServiceWorkerAssetsManifest { get; init; }
    internal string? ServiceWorkerPath { get; init; }
    internal string? CompletionPath { get; init; }
    internal string? CaughtExceptionsPath { get; init; }

    public required string OutputDirectory { get; init; }

    internal string ImagesDirectory => Path.Combine(OutputDirectory, "_images");

    public string? ImageCacheDirectory { get; init; }

    public required string ImageWorkDirectory { get; init; }
}

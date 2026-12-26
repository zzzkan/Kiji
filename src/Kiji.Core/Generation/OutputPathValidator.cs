using Kiji.Paths;
using Kiji.StaticAssets;

namespace Kiji.Generation;

internal static class OutputPathValidator
{
    internal static void Validate(ResolvedSitePaths options, StaticAssetManifest assets, string siteRoot, string cachePath,
        IEnumerable<string> inputPaths)
    {
        var output = PathContainment.Normalize(options.OutputDirectory);
        if (Path.Exists(Path.Combine(output, ".git")))
        {
            throw CreateContainsGitException(output, ".git");
        }

        if (PathContainment.Contains(output, PathContainment.Normalize(siteRoot)))
        {
            throw new InvalidOperationException("The output directory must not be the site root or one of its ancestors.");
        }

        foreach (var asset in assets.Assets)
        {
            if (PathContainment.Contains(output, PathContainment.Normalize(asset.Source)))
            {
                throw new InvalidOperationException($"Output directory '{output}' contains static asset source '{asset.Source}'. Choose a separate output directory.");
            }
        }

        ValidateInputs(output, new[] { options.ImageCacheDirectory, cachePath, Path.Combine(siteRoot, ".git") }
            .OfType<string>().Concat(assets.DiscoveryPatterns.Select(static pattern => pattern.Root)).Concat(inputPaths));
    }

    internal static InvalidOperationException CreateContainsGitException(string output, string relativePath) =>
        new($"Output directory '{output}' contains {relativePath}. Publishing replaces the output directory's contents: publish to another directory and copy the site from there.");

    internal static void ValidateInputs(string outputPath, IEnumerable<string> inputPaths)
    {
        var output = PathContainment.Normalize(outputPath);
        foreach (var input in inputPaths.Select(PathContainment.Normalize)
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal))
        {
            if (PathContainment.Contains(output, input) || PathContainment.Contains(input, output))
            {
                throw new InvalidOperationException($"Output directory '{output}' overlaps source or cache directory '{input}'. Choose a separate output directory.");
            }
        }
    }
}

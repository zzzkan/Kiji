using Kiji.Paths;
using Kiji.StaticAssets;
using Microsoft.Extensions.FileSystemGlobbing;

namespace Kiji.Hosting;

internal sealed class StaticAssetWatchFilter
{
    private readonly string _root;
    private readonly HashSet<string> _files;
    private readonly HashSet<string> _directories;
    private readonly Matcher _discovery = new();
    private readonly bool _hasDiscovery;
    private readonly Lock _lock = new();

    internal StaticAssetWatchFilter(string root, StaticAssetManifest manifest)
    {
        _root = PathContainment.Normalize(root);
        _files = new(PathContainment.Comparer);
        _directories = new(PathContainment.Comparer);
        foreach (var asset in manifest.Assets)
        {
            if (IsUnderRoot(asset.Source)) { Remember(asset.Source); }
        }
        foreach (var (patternRoot, pattern) in manifest.DiscoveryPatterns)
        {
            if (PathContainment.Comparer.Equals(_root, PathContainment.Normalize(patternRoot)))
            {
                _discovery.AddInclude(pattern);
                _hasDiscovery = true;
            }
        }
        if (_hasDiscovery && Directory.Exists(_root))
        {
            foreach (var file in _discovery.GetResultsInFullPath(_root)) { Remember(file); }
        }
    }

    internal bool AffectsAsset(string path)
    {
        path = PathContainment.Normalize(path);
        lock (_lock)
        {
            if (_files.Contains(path) || _directories.Contains(path)) { return true; }
            if (!_hasDiscovery || !IsUnderRoot(path)) { return false; }
            if (Directory.Exists(path))
            {
                var found = false;
                try
                {
                    foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                    {
                        if (!_discovery.Match(Path.GetRelativePath(_root, file)).HasMatches) { continue; }
                        Remember(file);
                        found = true;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    return true;
                }
                return found;
            }
            if (!_discovery.Match(Path.GetRelativePath(_root, path)).HasMatches) { return false; }
            Remember(path);
            return true;
        }
    }

    private bool IsUnderRoot(string path) => path.StartsWith(_root + Path.DirectorySeparatorChar, PathContainment.Comparison);

    private void Remember(string file)
    {
        _files.Add(file);
        for (var directory = Path.GetDirectoryName(file); directory is not null; directory = Path.GetDirectoryName(directory))
        {
            _directories.Add(directory);
            if (!IsUnderRoot(directory)) { break; }
        }
    }
}

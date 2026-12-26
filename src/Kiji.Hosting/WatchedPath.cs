using Kiji.Paths;

namespace Kiji.Hosting;

internal sealed class WatchedPath(string path, Func<string, bool>? affectsAsset = null)
{
    internal string Path { get; } = PathContainment.Normalize(path);
    internal WatchedPathSource Source => affectsAsset is null ? WatchedPathSource.Content : WatchedPathSource.Static;

    internal string WatchRoot
    {
        get
        {
            var ancestor = Directory.GetParent(Path);
            while (ancestor is not null && !ancestor.Exists) { ancestor = ancestor.Parent; }
            return ancestor?.FullName ?? Path;
        }
    }

    internal bool Affects(string candidate, WatcherChangeTypes change)
    {
        if (change != WatcherChangeTypes.Changed && PathContainment.Contains(candidate, Path)) { return true; }
        return PathContainment.Contains(Path, candidate) && (affectsAsset is null || affectsAsset(candidate));
    }
}

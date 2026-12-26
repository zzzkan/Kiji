namespace Kiji.Hosting;

internal sealed class WatchedPath(string path, Func<string, bool>? affectsAsset = null)
{
    internal string Path { get; } = System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(path));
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
        if (change != WatcherChangeTypes.Changed && Contains(candidate, Path)) { return true; }
        return Contains(Path, candidate) && (affectsAsset is null || affectsAsset(candidate));
    }

    internal static bool Contains(string parent, string child)
    {
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(parent, child, comparison)
            || child.StartsWith(System.IO.Path.EndsInDirectorySeparator(parent) ? parent : parent + System.IO.Path.DirectorySeparatorChar, comparison);
    }
}

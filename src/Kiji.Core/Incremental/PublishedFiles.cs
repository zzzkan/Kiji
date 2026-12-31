namespace Kiji.Incremental;

internal sealed class PublishedFiles
{
    private const string Source = "published-file";
    private HashSet<string> _paths = [];

    internal PublishedFiles(DependencyCatalog dependencies)
    {
        dependencies.RegisterSource(Source, GetDigest);
    }

    internal void Replace(IEnumerable<string> outputRelativePaths) => _paths = outputRelativePaths.ToHashSet(StringComparer.Ordinal);

    internal bool Contains(string path, BuildDependencyRecorder dependencies)
    {
        var digest = GetDigest(path);
        dependencies.AddValue(DependencyCatalog.ItemKey(Source, path), digest);
        return digest is not null;
    }

    private string? GetDigest(string path) => _paths.Contains(path) || _paths.Contains(path + "/index.html") ? Source : null;
}

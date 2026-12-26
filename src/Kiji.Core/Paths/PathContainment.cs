namespace Kiji.Paths;

internal static class PathContainment
{
    internal static StringComparison Comparison { get; } =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    internal static StringComparer Comparer { get; } = StringComparer.FromComparison(Comparison);

    internal static string ResolveUnderRoot(string root, string relativePath, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(relativePath);

        if (Path.IsPathFullyQualified(relativePath))
        {
            throw new InvalidOperationException(
                $"{description} '{relativePath}' must be relative to the output directory.");
        }

        var normalizedRoot = Normalize(root);
        var fullPath = Path.GetFullPath(Path.Combine(normalizedRoot, relativePath));
        if (Comparer.Equals(normalizedRoot, fullPath) || !Contains(normalizedRoot, fullPath))
        {
            throw new InvalidOperationException(
                $"{description} '{relativePath}' escapes the output directory.");
        }

        return fullPath;
    }

    internal static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    internal static bool Contains(string parent, string child)
    {
        return Comparer.Equals(parent, child)
            || child.StartsWith(Path.EndsInDirectorySeparator(parent) ? parent : parent + Path.DirectorySeparatorChar, Comparison);
    }
}

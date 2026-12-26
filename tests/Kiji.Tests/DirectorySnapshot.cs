using Xunit;

namespace Kiji.Tests;

internal sealed class DirectorySnapshot
{
    private DirectorySnapshot(SortedDictionary<string, (byte[] Bytes, DateTime LastWriteTimeUtc)> files)
    {
        Files = files;
    }

    internal SortedDictionary<string, (byte[] Bytes, DateTime LastWriteTimeUtc)> Files { get; }

    internal static DirectorySnapshot Read(string directory)
    {
        var files = new SortedDictionary<string, (byte[], DateTime)>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
        {
            files.Add(Path.GetRelativePath(directory, file).Replace('\\', '/'), (File.ReadAllBytes(file), File.GetLastWriteTimeUtc(file)));
        }
        return new DirectorySnapshot(files);
    }

    internal string? FirstDifference(string actualDirectory)
    {
        var actual = Read(actualDirectory).Files;
        if (Files.Keys.FirstOrDefault(path => !actual.ContainsKey(path)) is { } missing)
        {
            return $"{missing} (missing)";
        }

        if (actual.Keys.FirstOrDefault(path => !Files.ContainsKey(path)) is { } extra)
        {
            return $"{extra} (not expected)";
        }

        return Files.Keys.FirstOrDefault(path => !Files[path].Bytes.AsSpan().SequenceEqual(actual[path].Bytes));
    }

    internal void AssertMatches(string actualDirectory)
    {
        var difference = FirstDifference(actualDirectory);
        Assert.True(difference is null, $"{actualDirectory} differs from the expected files at {difference}.");
    }
}

using CsCheck;
using Kiji.Paths;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class PathContainmentTests
{
    [Fact]
    public void ResolveUnderRoot_ResolvesNestedRelativePath()
    {
        var root = Path.Combine(Path.GetTempPath(), "kiji-output");

        var result = PathContainment.ResolveUnderRoot(root, "docs/index.html", "Test output path");

        Assert.Equal(Path.GetFullPath(Path.Combine(root, "docs/index.html")), result);
    }

    [Fact]
    public void ResolveUnderRoot_RejectsAbsolutePath()
    {
        var root = Path.Combine(Path.GetTempPath(), "kiji-output");
        var absolute = Path.Combine(root, "index.html");

        var exception = Assert.Throws<InvalidOperationException>(
            () => PathContainment.ResolveUnderRoot(root, absolute, "Test output path"));

        Assert.Contains("must be relative", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../index.html")]
    [InlineData("docs/../../index.html")]
    public void ResolveUnderRoot_RejectsTraversal(string relativePath)
    {
        var root = Path.Combine(Path.GetTempPath(), "kiji-output");

        var exception = Assert.Throws<InvalidOperationException>(
            () => PathContainment.ResolveUnderRoot(root, relativePath, "Test output path"));

        Assert.Contains("escapes the output directory", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveUnderRoot_AcceptsExactlyThePathsThatStayBelowTheRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "kiji-output");
        var segment = Gen.OneOfConst("a", "B", ".", "..", "", "kiji-output", "kiji-output2");
        var separator = Gen.OneOfConst("/", "\\");
        var paths = Gen.Select(segment, separator).Array[1, 6]
            .Select(static parts => string.Concat(parts.Select(static (part, i) => (i == 0 ? "" : part.Item2) + part.Item1)))
            .Where(static path => !string.IsNullOrWhiteSpace(path));

        paths.Sample(
            path =>
            {
                string? resolved;
                try
                {
                    resolved = PathContainment.ResolveUnderRoot(root, path, "Test output path");
                }
                catch (InvalidOperationException)
                {
                    resolved = null;
                }

                Assert.Equal(StaysBelowRoot(root, path), resolved is not null);
                if (resolved is not null)
                {
                    Assert.StartsWith(root + Path.DirectorySeparatorChar, resolved, StringComparison.Ordinal);
                    Assert.NotEqual(root, Path.TrimEndingDirectorySeparator(resolved));
                }
            },
            iter: 10_000,
            print: static path => $"'{path}'");
    }

    private static bool StaysBelowRoot(string root, string path)
    {
        char[] separators = OperatingSystem.IsWindows() ? ['/', '\\'] : ['/'];
        if (separators.Contains(path[0]))
        {
            return false;
        }

        var rootSegments = root.Split(separators, StringSplitOptions.RemoveEmptyEntries);
        var segments = new List<string>(rootSegments);
        foreach (var segment in path.Split(separators))
        {
            if (segment is "" or ".")
            {
                continue;
            }

            if (segment != "..")
            {
                segments.Add(segment);
            }
            else if (segments.Count > 0)
            {
                segments.RemoveAt(segments.Count - 1);
            }
        }

        return segments.Count > rootSegments.Length && segments.Take(rootSegments.Length).SequenceEqual(rootSegments);
    }
}

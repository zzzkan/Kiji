using Kiji.Paths;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class PathContainmentTests
{
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "kiji-output");

    [Fact]
    public void ResolveUnderRoot_ResolvesNestedRelativePath()
    {
        var result = PathContainment.ResolveUnderRoot(Root, "docs/index.html", "Test output path");

        Assert.Equal(Path.GetFullPath(Path.Combine(Root, "docs/index.html")), result);
    }

    [Fact]
    public void ResolveUnderRoot_RejectsAbsolutePath()
    {
        var absolute = Path.Combine(Root, "index.html");

        var exception = Assert.Throws<InvalidOperationException>(
            () => PathContainment.ResolveUnderRoot(Root, absolute, "Test output path"));

        Assert.Contains("must be relative", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../index.html")]
    [InlineData("docs/../../index.html")]
    public void ResolveUnderRoot_RejectsTraversal(string relativePath)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => PathContainment.ResolveUnderRoot(Root, relativePath, "Test output path"));

        Assert.Contains("escapes the output directory", exception.Message, StringComparison.Ordinal);
    }
}

using Kiji.Generation;
using Kiji.Incremental;
using Kiji.Paths;
using Kiji.Rendering;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class StaticSiteGeneratorTests : IDisposable
{
    private readonly string _testDir = Directory.CreateTempSubdirectory("kiji-generator-").FullName;

    public void Dispose() => Directory.Delete(_testDir, recursive: true);

    private static OutputTree OpenOutput(string directory) => OutputTree.Open(
        new ResolvedSitePaths { OutputDirectory = directory, ImageWorkDirectory = directory + "-work" }, previous: null,
        new Dictionary<string, string>(), NullLogger.Instance);

    [Fact]
    public async Task RenderPagesAsync_PageOutputPathEscapingOutputDirectory_Throws()
    {
        var outputDir = Path.Combine(_testDir, "output");

        var request = new PageRenderRequest(
            SourceIdentifier: "/blog/{Slug}/",
            ComponentType: typeof(StaticSiteGeneratorTests),
            Parameters: new Dictionary<string, object?>(),
            RoutePath: "/blog/../",
            OutputRelativePath: Path.Combine("blog", "..", "..", "evil.txt"));

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            StaticSiteGenerator.RenderPagesAsync(
                OpenOutput(outputDir),
                [request],
                static async (_, output, _) => await output.WriteAsync("ignored"), new Dictionary<string, BuildManifestPage>(),
                NullLogger.Instance, CancellationToken.None));

        Assert.Contains("Page output path", exception.Message, StringComparison.Ordinal);
        Assert.Contains("escapes the output directory", exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_testDir, "evil.txt")));
    }
}

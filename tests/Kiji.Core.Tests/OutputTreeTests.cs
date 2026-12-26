using Kiji.Generation;
using Kiji.Incremental;
using Kiji.Paths;
using Kiji.StaticAssets;
using Kiji.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class OutputTreeTests : IDisposable
{
    private readonly string _testDir = Directory.CreateTempSubdirectory("kiji-output-tree-").FullName;

    public void Dispose() => Directory.Delete(_testDir, recursive: true);

    [Fact]
    public async Task MappedStaticAssets_AreRetainedRepairedAndRetiredByPublicPath()
    {
        var source = Path.Combine(_testDir, "library.css");
        await File.WriteAllTextAsync(source, "blue");
        var sourceStamp = File.GetLastWriteTimeUtc(source);
        var catalogPath = Path.Combine(_testDir, "assets.json");
        void WriteCatalog(string target)
        {
            TestSiteAssets.WriteManifest(catalogPath, [new StaticAsset(source, target)], []);
        }
        WriteCatalog("_content/library/first.css");
        var options = new ResolvedSitePaths
        {
            OutputDirectory = Path.Combine(_testDir, "dist"),
            ImageWorkDirectory = Path.Combine(_testDir, "work"),
            AssetManifestPath = catalogPath,
        };
        async Task Sync()
        {
            var output = OutputTree.Open(options, previous: null, new Dictionary<string, string>(), NullLogger.Instance);
            var files = await output.SyncStaticFilesAsync(StaticAssetManifest.Load(catalogPath, null, new Uri("https://example.com/")).Assets);
            output.Reconcile(new BuildManifest { StaticFiles = files });
        }
        await Sync();
        var first = Path.Combine(options.OutputDirectory, "_content", "library", "first.css");
        Assert.Equal("blue", await File.ReadAllTextAsync(first));

        await File.WriteAllTextAsync(source, "cyan");
        File.SetLastWriteTimeUtc(source, sourceStamp);
        await Sync();
        Assert.Equal("cyan", await File.ReadAllTextAsync(first));

        await File.WriteAllTextAsync(first, "bad!");
        await Sync();
        Assert.Equal("cyan", await File.ReadAllTextAsync(first));
        WriteCatalog("_content/library/second.css");
        await Sync();
        Assert.False(File.Exists(first));
        Assert.Equal("cyan", await File.ReadAllTextAsync(Path.Combine(options.OutputDirectory, "_content", "library", "second.css")));

        File.Delete(source);
        await Assert.ThrowsAsync<FileNotFoundException>(Sync);
    }
}

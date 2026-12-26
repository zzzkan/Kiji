using Kiji.Incremental;
using Kiji.Sitemaps;
using Xunit;

namespace Kiji.Tests;

public sealed class IncrementalCacheTests : IncrementalTestSite
{
    [Fact]
    public async Task IncrementalBuild_MalformedManifestFallsBackToFullBuild()
    {
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        var root = CreateSiteRoot("malformed");
        await BuildAsync(root, RecordRender);
        var manifestPath = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var original = await File.ReadAllTextAsync(manifestPath);
        var expected = DirectorySnapshot.Read(Path.Combine(root, "dist"));

        foreach (var damage in new[] { "old-schema", "old-code-identity", "invalid-json", "null-pages", "null-page", "duplicate-page", "missing-dependencies", "empty-parameter-hash", "outside-output", "null-bundle", "outside-bundle" })
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(original)!;
            var pages = json["Pages"]!.AsArray();
            switch (damage)
            {
                case "old-schema": json["SchemaVersion"] = 2; break;
                case "old-code-identity":
                    json["CodeDependencies"] = new System.Text.Json.Nodes.JsonArray("Kiji:" + new string('a', 64));
                    break;
                case "null-bundle": json["HtmlFile"] = null; break;
                case "outside-bundle": json["HtmlFile"] = "html-../outside.bin"; break;
                case "empty-parameter-hash": pages[0]!["ParametersHash"] = ""; break;
                case "null-pages": json["Pages"] = null; break;
                case "null-page": pages[0] = null; break;
                case "duplicate-page": pages.Add(pages[0]!.DeepClone()); break;
                case "missing-dependencies": pages[0]!["Dependencies"] = null; break;
                case "outside-output": pages[0]!["AdditionalOutputs"] = new System.Text.Json.Nodes.JsonArray("../outside"); break;
            }
            var previousRenders = renders;
            await File.WriteAllTextAsync(manifestPath, damage == "invalid-json" ? "{" : json.ToJsonString());
            await BuildAsync(root, RecordRender);
            Assert.True(renders > previousRenders, damage);
            var rebuilt = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!;
            Assert.Equal(BuildManifest.CurrentSchemaVersion, rebuilt["SchemaVersion"]!.GetValue<int>());
            expected.AssertMatches(Path.Combine(root, "dist"));
        }
    }

    [Fact]
    public async Task MissingCache_RendersPagesButPreservesIdenticalFiles_AndRepairsDamage()
    {
        var root = CreateSiteRoot("missing-cache");
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, RecordRender);
        var firstRenders = renders;
        var page = Path.Combine(root, "dist", "md", "stable", "index.html");
        var manifest = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var original = await File.ReadAllBytesAsync(page);
        var stamp = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(page, stamp);
        File.Delete(manifest);
        await BuildAsync(root, RecordRender);
        Assert.Equal(firstRenders * 2, renders);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(page));

        var damaged = (byte[])original.Clone();
        damaged[0] ^= 1;
        await File.WriteAllBytesAsync(page, damaged);
        File.SetLastWriteTimeUtc(page, stamp);
        File.Delete(manifest);
        await BuildAsync(root, RecordRender);
        Assert.Equal(firstRenders * 3, renders);
        Assert.Equal(original, await File.ReadAllBytesAsync(page));
        Assert.NotEqual(stamp, File.GetLastWriteTimeUtc(page));
    }

    [Fact]
    public async Task InputChangedDuringRendering_DoesNotReplaceSuccessfulManifest()
    {
        var root = CreateSiteRoot("changed-during-render");
        await BuildAsync(root);
        var manifestPath = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var manifest = await File.ReadAllBytesAsync(manifestPath);
        await WritePostAsync(root, "stable", "Stable Post", "Body before rendering.");
        var changed = 0;
        await Assert.ThrowsAnyAsync<Exception>(() => BuildAsync(root, () =>
        {
            if (Interlocked.Exchange(ref changed, 1) == 0)
            {
                var input = Path.Combine(root, "content", "stable.md");
                var stamp = File.GetLastWriteTimeUtc(input);
                File.WriteAllText(input, File.ReadAllText(input).Replace("Body before rendering.", "Body during rendering.", StringComparison.Ordinal));
                File.SetLastWriteTimeUtc(input, stamp);
            }
        }));
        Assert.Equal(manifest, await File.ReadAllBytesAsync(manifestPath));
        await BuildAsync(root);
        Assert.Contains("Body during rendering.", await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "stable", "index.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CacheOnly_RestoresHtmlInDifferentCheckoutWithoutRendering()
    {
        var original = CreateSiteRoot("original");
        var moved = CreateSiteRoot("moved");
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        await BuildAsync(original, Record);
        CopyTree(Path.Combine(original, ".kiji"), Path.Combine(moved, ".kiji"));
        Directory.Delete(Path.Combine(original, "content"), recursive: true);
        var count = renders;
        await BuildAsync(moved, Record);
        Assert.Equal(count, renders);
        DirectorySnapshot.Read(Path.Combine(original, "dist")).AssertMatches(Path.Combine(moved, "dist"));
    }

    [Fact]
    public async Task OutputStamps_AreNotTrustedInAnotherCheckout()
    {
        var original = CreateSiteRoot("stamp-original");
        var moved = CreateSiteRoot("stamp-moved");
        await BuildAsync(original);
        CopyTree(Path.Combine(original, ".kiji"), Path.Combine(moved, ".kiji"));
        CopyTree(Path.Combine(original, "dist"), Path.Combine(moved, "dist"));
        var relative = Path.Combine("dist", "md", "stable", "index.html");
        var bytes = File.ReadAllBytes(Path.Combine(moved, relative));
        bytes[0] ^= 1;
        File.WriteAllBytes(Path.Combine(moved, relative), bytes);
        File.SetLastWriteTimeUtc(Path.Combine(moved, relative), File.GetLastWriteTimeUtc(Path.Combine(original, relative)));
        var renders = 0;
        await BuildAsync(moved, () => Interlocked.Increment(ref renders));
        Assert.Equal(0, renders);
        DirectorySnapshot.Read(Path.Combine(original, "dist")).AssertMatches(Path.Combine(moved, "dist"));
    }

    [Fact]
    public async Task UnchangedBuild_PreservesManifest_AndRestoreOnlyUpdatesStamps()
    {
        var root = CreateSiteRoot("unchanged-cache");
        await BuildAsync(root);
        await WritePostAsync(root, "stable", "Edited", "Updated before the no-change check.");
        await BuildAsync(root);
        var path = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var bytes = await File.ReadAllBytesAsync(path);
        var stamp = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);
        await BuildAsync(root);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        var htmlFile = (await TestManifest.ReadAsync(root)).HtmlFile;
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await BuildAsync(root);
        Assert.Equal(htmlFile, (await TestManifest.ReadAsync(root)).HtmlFile);
        bytes = await File.ReadAllBytesAsync(path);
        File.SetLastWriteTimeUtc(path, stamp);
        await BuildAsync(root);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MissingAndCorruptCachedHtml_RegeneratesOnlyAffectedPage(bool missing, bool keepOutput)
    {
        var root = CreateSiteRoot("damaged");
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, Record);
        var manifest = await TestManifest.ReadAsync(root);
        var stable = manifest.Pages.Single(p => p.RoutePath == "/md/stable/");
        var cache = Path.Combine(root, ".kiji", "cache");
        if (missing)
        {
            stable.HtmlOffset = int.MaxValue;
            await File.WriteAllBytesAsync(Path.Combine(cache, "manifest.json"), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                manifest, BuildManifestJsonContext.Default.BuildManifest));
        }
        else
        {
            var bundlePath = Path.Combine(cache, manifest.HtmlFile);
            var bytes = await File.ReadAllBytesAsync(bundlePath);
            bytes[stable.HtmlOffset] ^= 1;
            await File.WriteAllBytesAsync(bundlePath, bytes);
        }
        if (!keepOutput) { Directory.Delete(Path.Combine(root, "dist"), recursive: true); }
        var count = renders;
        await BuildAsync(root, Record);
        Assert.Equal(count + 1, renders);
        var repaired = (await TestManifest.ReadAsync(root)).Pages.Single(page => page.RoutePath == stable.RoutePath);
        Assert.Equal(stable.OutputHash, BuildFingerprint.HashBytes(repaired.Html!.Value.Span));
    }

    [Fact]
    public async Task MissingHtmlBundle_RebuildsAndMatchesCleanOutput()
    {
        var root = CreateSiteRoot("missing-bundle");
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, Record);
        var count = renders;
        var manifest = await TestManifest.ReadAsync(root);
        File.Delete(Path.Combine(root, ".kiji", "cache", manifest.HtmlFile));
        await BuildAsync(root, Record);
        Assert.Equal(count * 2, renders);
        var clean = CreateSiteRoot("clean-bundle");
        await BuildAsync(clean);
        DirectorySnapshot.Read(Path.Combine(clean, "dist")).AssertMatches(Path.Combine(root, "dist"));
    }

    [Fact]
    public async Task FailedBuild_KeepsPreviousManifestAndCanRecover()
    {
        var root = CreateSiteRoot("failed");
        await BuildAsync(root);
        var path = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var previous = await File.ReadAllBytesAsync(path);
        await WritePostAsync(root, "stable", "Changed", "Changed body.");
        await Assert.ThrowsAnyAsync<Exception>(() => BuildAsync(root, () => throw new InvalidOperationException("render failed")));
        Assert.Equal(previous, await File.ReadAllBytesAsync(path));
        await BuildAsync(root);
        Assert.Contains("Changed body.", await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "stable", "index.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedBuild_KeepsPreviousSitemap()
    {
        var root = CreateSiteRoot("failed-sitemap");
        async Task PublishAsync(Action? onRender = null)
        {
            var builder = CreateBuilder(root, onRender);
            builder.AddSitemap();
            await using var app = builder.BuildSite();
            await app.PublishAsync(Path.Combine(root, "dist"));
        }

        await PublishAsync();
        var path = Path.Combine(root, "dist", "sitemap.xml");
        var previous = await File.ReadAllBytesAsync(path);
        await WritePostAsync(root, "added", "Added", "Added body.");
        await Assert.ThrowsAnyAsync<Exception>(() => PublishAsync(() => throw new InvalidOperationException("render failed")));
        Assert.Equal(previous, await File.ReadAllBytesAsync(path));
        await PublishAsync();
        Assert.Contains("/md/added/", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuccessfulBuild_ReplacesCachedHtmlAndCollectsRetiredBlobs()
    {
        var root = CreateSiteRoot("collection");
        await BuildAsync(root);
        var cache = Path.Combine(root, ".kiji", "cache");
        Directory.CreateDirectory(Path.Combine(cache, "pages"));
        await File.WriteAllTextAsync(Path.Combine(cache, "pages", "retired"), "old cache format");
        var retiredManifest = Path.Combine(cache, "build-manifest.json");
        await File.WriteAllTextAsync(retiredManifest, "obsolete");
        for (var iteration = 0; iteration < 2; iteration++)
        {
            await WritePostAsync(root, "stable", "Revision " + iteration, "New body " + iteration);
            await BuildAsync(root);
            var manifest = await TestManifest.ReadAsync(root);
            Assert.False(Directory.Exists(Path.Combine(cache, "pages")));
            Assert.False(File.Exists(retiredManifest));
            foreach (var page in manifest.Pages)
            {
                Assert.Equal(page.OutputHash, BuildFingerprint.HashBytes(page.Html!.Value.Span));
                Assert.Equal(page.Html.Value.ToArray(), await File.ReadAllBytesAsync(Path.Combine(root, "dist", page.OutputRelativePath)));
            }
            Assert.Single(Directory.GetFiles(cache, "html-*.bin"));
        }
    }

    [Fact]
    public async Task ConcurrentPublish_SerializesCacheTransactions()
    {
        var root = CreateSiteRoot("parallel");
        await Task.WhenAll(BuildAsync(root), BuildAsync(root));
        Assert.True((await TestManifest.ReadAsync(root)).IsValid());
        var scratch = CreateSiteRoot("parallel-scratch");
        await BuildAsync(scratch);
        DirectorySnapshot.Read(Path.Combine(scratch, "dist")).AssertMatches(Path.Combine(root, "dist"));
    }

    [Fact]
    public async Task NewOutputDirectory_RecordsTheStampsAListingReports()
    {
        var root = CreateSiteRoot("new-output");
        var output = Path.Combine(root, "dist");
        Assert.False(Directory.Exists(output));
        await BuildAsync(root);

        var manifest = await TestManifest.ReadAsync(root);
        Assert.NotEmpty(manifest.Pages);
        foreach (var page in manifest.Pages)
        {
            Assert.Equal(OutputStamp.Read(Path.Combine(output, page.OutputRelativePath)), page.Stamp);
            foreach (var additional in page.AdditionalOutputs)
            {
                Assert.Equal(OutputStamp.Read(Path.Combine(output, additional.RelativePath)), additional.Stamp);
            }
        }
        var scratch = CreateSiteRoot("new-output-listed");
        Directory.CreateDirectory(Path.Combine(scratch, "dist"));
        await BuildAsync(scratch);
        DirectorySnapshot.Read(Path.Combine(scratch, "dist")).AssertMatches(output);
    }

    private static void CopyTree(string source, string destination)
    {
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }
        foreach (var path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, overwrite: true);
        }
    }
}

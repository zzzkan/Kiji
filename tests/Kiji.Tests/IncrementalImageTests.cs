using Kiji.Images;
using Kiji.Incremental;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace Kiji.Tests;

public sealed class IncrementalImageTests : IncrementalTestSite
{
    [Fact]
    public async Task SharedImages_TrackAllReferrersRestoreRepairAndCollectOnlyAfterLastReference()
    {
        var root = CreateSiteRoot("shared-images");
        var imagePath = Path.Combine(root, "content", "shared", "photo.png");
        Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
        Directory.CreateDirectory(Path.Combine(root, "content", "a"));
        Directory.CreateDirectory(Path.Combine(root, "content", "b"));
        await WritePostAsync(root, "a/first", "First", "![Photo](../shared/photo.png)");
        await WritePostAsync(root, "b/second", "Second", "![Photo](../shared/./photo.png)");
        TestImages.WritePng(imagePath, 1200, 800, SKColors.Red);
        var renders = 0;
        await using var site = CreateBuilder(root, () => Interlocked.Increment(ref renders)).BuildSite();
        await site.PublishAsync("dist");
        var initialRenders = renders;
        var manifest = await TestManifest.ReadAsync(root);
        var pages = manifest.Pages.Where(page => page.AdditionalOutputs.Count > 0).ToArray();
        Assert.Equal(2, pages.Length);
        Assert.Equal(pages[0].AdditionalOutputs.Select(output => output.RelativePath),
            pages[1].AdditionalOutputs.Select(output => output.RelativePath));
        Assert.Equal(4, Directory.GetFiles(Path.Combine(root, "dist"), "*.webp", SearchOption.AllDirectories).Length);
        var oldPaths = pages[0].AdditionalOutputs.Select(output => Path.Combine(root, "dist", output.RelativePath)).ToArray();
        foreach (var page in pages)
        {
            var html = await File.ReadAllTextAsync(Path.Combine(root, "dist", page.OutputRelativePath));
            Assert.All(page.AdditionalOutputs, output =>
                Assert.Contains("/" + output.RelativePath.Replace('\\', '/'), html, StringComparison.Ordinal));
        }
        await site.PublishAsync("dist");
        Assert.Equal(initialRenders, renders);
        var initialOutput = DirectorySnapshot.Read(Path.Combine(root, "dist"));
        var damaged = pages[0].AdditionalOutputs[0];
        await File.WriteAllTextAsync(Path.Combine(root, ".kiji", "cache", "images", damaged.Hash), "broken");
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await site.PublishAsync("dist");
        Assert.Equal(initialRenders, renders);
        initialOutput.AssertMatches(Path.Combine(root, "dist"));

        TestImages.WritePng(imagePath, 1200, 800, SKColors.Blue);
        await site.PublishAsync("dist");
        Assert.Equal(initialRenders + 2, renders);
        Assert.All(oldPaths, path => Assert.False(File.Exists(path)));
        Assert.Equal(4, Directory.GetFiles(Path.Combine(root, "dist"), "*.webp", SearchOption.AllDirectories).Length);
        var updated = DirectorySnapshot.Read(Path.Combine(root, "dist"));
        Directory.Delete(Path.Combine(root, ".kiji", "cache"), recursive: true);
        await site.PublishAsync("dist");
        updated.AssertMatches(Path.Combine(root, "dist"));

        File.Delete(Path.Combine(root, "content", "a", "first.md"));
        await site.PublishAsync("dist");
        Assert.Equal(4, Directory.GetFiles(Path.Combine(root, "dist"), "*.webp", SearchOption.AllDirectories).Length);
        File.Delete(Path.Combine(root, "content", "b", "second.md"));
        await site.PublishAsync("dist");
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "dist"), "*.webp", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData("Photo.png", "photo.png")]
    [InlineData("σ.png", "ς.png")]
    public async Task CaseDistinctImageInputs_InvalidateIndependentlyAndShareIdenticalVariants(string firstName, string secondName)
    {
        var root = CreateSiteRoot("case-distinct-images");
        var upper = Path.Combine(root, "content", firstName);
        var lower = Path.Combine(root, "content", secondName);
        TestImages.WritePng(upper, 32, 32, SKColors.Red);
        Assert.SkipWhen(File.Exists(lower), "This filesystem aliases the two image names.");
        TestImages.WritePng(lower, 32, 32, SKColors.Red);
        await WritePostAsync(root, "stable", "Images", $"![First]({firstName})\n\n![Second]({secondName})");
        var renders = 0;
        await using var site = CreateBuilder(root, () => Interlocked.Increment(ref renders)).BuildSite();
        await site.PublishAsync("dist");
        var firstRenders = renders;
        var manifest = await TestManifest.ReadAsync(root);
        var page = manifest.Pages.Single(page => page.RoutePath == "/md/stable/");
        Assert.Contains(page.Dependencies, dependency => dependency.Key == "content/" + firstName);
        Assert.Contains(page.Dependencies, dependency => dependency.Key == "content/" + secondName);
        Assert.Single(page.AdditionalOutputs);
        TestImages.WritePng(lower, 32, 32, SKColors.Blue);
        await site.PublishAsync("dist");
        Assert.Equal(firstRenders + 1, renders);
        page = (await TestManifest.ReadAsync(root)).Pages.Single(page => page.RoutePath == "/md/stable/");
        Assert.Equal(2, page.AdditionalOutputs.Count);
        var expected = DirectorySnapshot.Read(Path.Combine(root, "dist"));
        Directory.Delete(Path.Combine(root, ".kiji", "cache"), recursive: true);
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await site.PublishAsync("dist");
        expected.AssertMatches(Path.Combine(root, "dist"));
    }

    [Fact]
    public async Task SharedCustomImages_KeepCarriedVersionsWhenARecipeIsRegenerated()
    {
        var root = CreateSiteRoot("varying-shared-images");
        await WritePostAsync(root, "stable", "Stable", "![Photo](source.png)");
        await WritePostAsync(root, "changing", "Changing", "![Photo](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1, 2, 3]);
        var processor = new TestSite.PageServices.VaryingImageProcessor();
        var renders = 0;
        var builder = CreateBuilder(root, () => Interlocked.Increment(ref renders));
        builder.Services.AddSingleton<IImageProcessor>(processor);
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        Assert.Equal(1, processor.Calls);
        var initial = await TestManifest.ReadAsync(root);
        var carried = initial.Pages.Single(page => page.RoutePath == "/md/stable/");
        var oldImage = Assert.Single(carried.AdditionalOutputs);
        var original = await File.ReadAllBytesAsync(Path.Combine(root, "dist", oldImage.RelativePath));
        var firstRenders = renders;
        Directory.Delete(Path.Combine(root, ".kiji", "cache", "image-records"), recursive: true);
        await WritePostAsync(root, "changing", "Changing", "Updated body.\n\n![Photo](source.png)");
        await site.PublishAsync("dist");
        Assert.Equal(firstRenders + 1, renders);
        Assert.Equal(2, processor.Calls);
        var updated = await TestManifest.ReadAsync(root);
        Assert.True(updated.IsValid());
        var changed = updated.Pages.Single(page => page.RoutePath == "/md/changing/");
        Assert.NotEqual(oldImage.RelativePath, Assert.Single(changed.AdditionalOutputs).RelativePath);
        Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(root, "dist", oldImage.RelativePath)));
        foreach (var page in updated.Pages.Where(page => page.AdditionalOutputs.Count > 0))
        {
            var html = await File.ReadAllTextAsync(Path.Combine(root, "dist", page.OutputRelativePath));
            foreach (var output in page.AdditionalOutputs)
            {
                Assert.Equal(output.Hash, BuildFingerprint.HashFile(Path.Combine(root, "dist", output.RelativePath)));
                Assert.Contains(output.RelativePath.Replace('\\', '/'), html, StringComparison.Ordinal);
            }
        }
        await site.PublishAsync("dist");
        Assert.Equal(firstRenders + 1, renders);
        Assert.Equal(2, processor.Calls);
    }

    [Theory]
    [InlineData("absolute")]
    [InlineData("relative")]
    [InlineData("linked-root")]
    public async Task ExternalContentWithImages_RendersWithoutPortablePageRecipes(string rootKind)
    {
        Assert.SkipWhen(rootKind == "linked-root" && OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("external-site");
        var external = CreateSiteRoot("external-content");
        await WritePostAsync(external, "stable", "External image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(external, "content", "source.png"), [1, 2, 3]);
        var directory = Path.Combine(external, "content");
        if (rootKind == "relative") { directory = Path.GetRelativePath(root, directory); }
        if (rootKind == "linked-root")
        {
            directory = Path.Combine(root, "linked-content");
            Directory.CreateSymbolicLink(directory, Path.Combine(external, "content"));
        }
        var builder = CreateBuilder(root, directory: directory);
        builder.Services.AddSingleton<IImageProcessor, TrackingImageProcessor>();
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        var page = (await TestManifest.ReadAsync(root)).Pages.Single(page => page.RoutePath == "/md/stable/");
        if (rootKind != "linked-root")
        {
            Assert.Null(page.ParametersHash);
            Assert.Empty(page.ImageRequests);
        }
        Assert.Single(page.AdditionalOutputs);
        Assert.Contains("/_images/", await File.ReadAllTextAsync(Path.Combine(root, "dist", page.OutputRelativePath)), StringComparison.Ordinal);
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await site.PublishAsync("dist");
        Assert.True(File.Exists(Path.Combine(root, "dist", page.AdditionalOutputs[0].RelativePath)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CachedImages_RejectReplacedLinksWithAndWithoutRepair(bool repair)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("cached-image-link");
        var source = Path.Combine(root, "content", "source.png");
        var target = Path.Combine(_testDir, "outside.png");
        await File.WriteAllBytesAsync(source, [1, 2, 3]);
        File.Copy(source, target);
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        var builder = CreateBuilder(root);
        builder.Services.AddSingleton<IImageProcessor, TrackingImageProcessor>();
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        File.Delete(source);
        File.CreateSymbolicLink(source, target);
        if (repair)
        {
            Directory.Delete(Path.Combine(root, "dist"), recursive: true);
            Directory.Delete(Path.Combine(root, ".kiji", "cache", "images"), recursive: true);
        }
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => site.PublishAsync("dist"));
        Assert.Contains("symbolic links", exception.Message, StringComparison.Ordinal);
        Assert.Contains("/md/stable/", exception.Message, StringComparison.Ordinal);
        Assert.Contains("stable.md", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnixBackslashInSourceDirectory_PublishesAndRestoresImages()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Backslashes are Windows path separators.");
        var root = CreateSiteRoot("backslash-source");
        var directory = Path.Combine(root, "content", @"notes\2024");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "index.md"), "---\ntitle: Notes\n---\n![Image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(directory, "source.png"), [1, 2, 3]);
        var builder = CreateBuilder(root);
        builder.Services.AddSingleton<IImageProcessor, TrackingImageProcessor>();
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        var expected = DirectorySnapshot.Read(Path.Combine(root, "dist"));
        await site.PublishAsync("dist");
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await site.PublishAsync("dist");
        expected.AssertMatches(Path.Combine(root, "dist"));
    }

    [Fact]
    public async Task CacheOnly_RepairsImagesWithoutRenderingHtml()
    {
        var root = CreateSiteRoot("images");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1, 2, 3]);
        await using var processor = new TrackingImageProcessor();
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        async Task Build()
        {
            var builder = CreateBuilder(root, Record);
            builder.Services.AddSingleton<IImageProcessor>(processor);
            await using var app = builder.BuildSite();
            await app.PublishAsync("dist");
        }
        await Build();
        var count = renders;
        var manifest = await TestManifest.ReadAsync(root);
        var output = Assert.Single(manifest.Pages.SelectMany(p => p.AdditionalOutputs));
        await File.WriteAllTextAsync(Path.Combine(root, ".kiji", "cache", "images", output.Hash), "broken");
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await Build();
        Assert.Equal(count, renders);
        Assert.Equal(2, processor.Calls);
        Assert.Equal(output.Hash, BuildFingerprint.HashFile(Path.Combine(root, "dist", output.RelativePath)));
    }

    [Fact]
    public async Task CacheOnly_FailedImageRepair_ReportsImageAndMarkdown()
    {
        var root = CreateSiteRoot("images");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1, 2, 3]);
        async Task Build(TrackingImageProcessor processor)
        {
            var builder = CreateBuilder(root);
            builder.Services.AddSingleton<IImageProcessor>(_ => processor);
            await using var app = builder.BuildSite();
            await app.PublishAsync("dist");
        }
        await Build(new TrackingImageProcessor());
        var output = Assert.Single((await TestManifest.ReadAsync(root)).Pages.SelectMany(page => page.AdditionalOutputs));
        File.Delete(Path.Combine(root, ".kiji", "cache", "images", output.Hash));
        File.Delete(Path.Combine(root, "dist", output.RelativePath));
        var failure = new InvalidDataException("Out of ink.");
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => Build(new TrackingImageProcessor { BeforeWriteAsync = _ => throw failure }));
        Assert.Contains("source.png", exception.Message, StringComparison.Ordinal);
        Assert.Contains("stable.md", exception.Message, StringComparison.Ordinal);
        Assert.Same(failure, exception.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnedImages_UseStampsAndRestoreVerifiedCache(bool preserveStamp)
    {
        var root = CreateSiteRoot("image-stamps");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1, 2, 3]);
        await using var processor = new TrackingImageProcessor();
        async Task Build()
        {
            var builder = CreateBuilder(root);
            builder.Services.AddSingleton<IImageProcessor>(processor);
            await using var app = builder.BuildSite();
            await app.PublishAsync("dist");
        }
        await Build();
        var output = Assert.Single((await TestManifest.ReadAsync(root)).Pages.SelectMany(page => page.AdditionalOutputs));
        var path = Path.Combine(root, "dist", output.RelativePath);
        var original = File.ReadAllBytes(path);
        var changed = original.ToArray();
        changed[0] ^= 1;
        File.WriteAllBytes(path, changed);
        File.SetLastWriteTimeUtc(path, preserveStamp ? output.Stamp!.Value.LastWriteTimeUtc : output.Stamp!.Value.LastWriteTimeUtc.AddMinutes(-1));
        await Build();
        Assert.Equal(preserveStamp ? changed : original, File.ReadAllBytes(path));
        File.Delete(path);
        await Build();
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(1, processor.Calls);
    }
}

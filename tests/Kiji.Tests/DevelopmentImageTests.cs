using System.Net;
using Kiji.Images;
using Kiji.Images.Skia;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace Kiji.Tests;

public sealed class DevelopmentImageTests : IncrementalTestSite
{
    [Theory]
    [InlineData("/kiji/")]
    [InlineData("/%E6%97%A5%E6%9C%AC/")]
    public async Task DevelopmentBuiltInImages_ReusesVariantsAcrossReloadAndRestart(string basePath)
    {
        var root = CreateSiteRoot("dev-reuse-images");
        await WritePostAsync(root, "stable", "Image", "![Image](source.png)");
        TestImages.WritePng(Path.Combine(root, "content", "source.png"), 700, 400, SKColors.Red);
        var count = 0;
        var processor = new ImageProcessor { BeforeEncodeAsync = (_, _) => { Interlocked.Increment(ref count); return Task.CompletedTask; } };
        for (var start = 0; start < 2; start++)
        {
            var builder = CreateBuilder(root, serve: true);
            builder.UseSiteInfo(new SiteInfo { Name = "Images", BaseUrl = new Uri("https://example.com" + basePath) });
            builder.Services.AddSingleton<IImageProcessor>(_ => processor);
            await using var app = builder.BuildSite();
            var work = Path.Combine(root, ".kiji", "dev-work", "abandoned");
            Directory.CreateDirectory(work);
            await File.WriteAllTextAsync(Path.Combine(work, "unfinished"), "interrupted generation");
            await using var served = await app.ServeAsync();
            Assert.False(Directory.Exists(work));
            var first = await served.Client.GetStringAsync(basePath + "md/stable/");
            var expectedCount = count;
            Assert.Equal(3, expectedCount);
            var stamps = DirectorySnapshot.Read(Path.Combine(root, ".kiji", "dev-site", "_images"));
            await served.Server.ReloadAfterCodeUpdateAsync();
            Assert.Equal(first, await served.Client.GetStringAsync(basePath + "md/stable/"));
            Assert.Equal(expectedCount, count);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var socket = await served.ConnectReloadAsync(timeout.Token);
            await WritePostAsync(root, "stable", "Image", $"Saved {start}.\n\n![Image](source.png)");
            await socket.ReceiveAsync(new byte[64], timeout.Token);
            var saved = await served.Client.GetStringAsync(basePath + "md/stable/");
            Assert.Contains($"Saved {start}.", saved, StringComparison.Ordinal);
            Assert.Equal(ImageSource(first), ImageSource(saved));
            Assert.Equal(expectedCount, count);
            await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, null, timeout.Token);
            foreach (var (path, entry) in stamps.Files)
            { Assert.Equal(entry.LastWriteTimeUtc, File.GetLastWriteTimeUtc(Path.Combine(root, ".kiji", "dev-site", "_images", path))); }
        }
    }

    [Theory]
    [InlineData("/kiji/")]
    [InlineData("/%E6%97%A5%E6%9C%AC/")]
    public async Task DevelopmentCustomImages_CollectRetiredVariantsOnReload(string basePath)
    {
        var root = CreateSiteRoot("dev-custom-images");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1]);
        var builder = CreateBuilder(root, serve: true);
        builder.UseSiteInfo(new SiteInfo { Name = "Images", BaseUrl = new Uri("https://example.com" + basePath) });
        builder.Services.AddSingleton<IImageProcessor, TestSite.PageServices.VaryingImageProcessor>();
        await using var app = builder.BuildSite();
        await using var served = await app.ServeAsync();
        var images = Path.Combine(root, ".kiji", "dev-site", "_images");
        var previous = ImageSource(await served.Client.GetStringAsync(basePath + "md/stable/"));
        for (var index = 0; index < 3; index++)
        {
            await served.Server.ReloadAfterCodeUpdateAsync();
            var current = ImageSource(await served.Client.GetStringAsync(basePath + "md/stable/"));
            Assert.NotEqual(previous, current);
            Assert.NotEmpty(await served.Client.GetByteArrayAsync(current));
            Assert.Single(Directory.GetFiles(images, "*", SearchOption.AllDirectories));
            previous = current;
        }
    }

    [Fact]
    public async Task DevelopmentImageCleanupFailure_DoesNotPreventRefreshAndRetries()
    {
        var root = CreateSiteRoot("dev-locked-images");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1]);
        var builder = CreateBuilder(root, serve: true);
        builder.Services.AddSingleton<IImageProcessor, TestSite.PageServices.VaryingImageProcessor>();
        await using var app = builder.BuildSite();
        await using var served = await app.ServeAsync();
        var first = ImageSource(await served.Client.GetStringAsync("/md/stable/"));
        var path = Path.Combine(root, ".kiji", "dev-site", first.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
        File.Delete(path);
        Directory.CreateDirectory(path);
        await served.Server.ReloadAfterCodeUpdateAsync();
        var second = ImageSource(await served.Client.GetStringAsync("/md/stable/"));
        Assert.NotEqual(first, second);
        Assert.NotEmpty(await served.Client.GetByteArrayAsync(second));
        Assert.True(Directory.Exists(path));
        Directory.Delete(path);
        await File.WriteAllTextAsync(path, "retired file is now deletable");
        await served.Server.ReloadAfterCodeUpdateAsync();
        Assert.NotEmpty(await served.Client.GetStringAsync("/md/stable/"));
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData("/kiji/", "local")]
    [InlineData("/kiji/", "external")]
    [InlineData("/kiji/", "linked")]
    [InlineData("/%E6%97%A5%E6%9C%AC/", "local")]
    [InlineData("/%E6%97%A5%E6%9C%AC/", "external")]
    [InlineData("/%E6%97%A5%E6%9C%AC/", "linked")]
    public async Task DevelopmentImages_ReloadSharedVariantsUnderBasePathWithoutChangingPublishCache(string basePath, string rootKind)
    {
        Assert.SkipWhen(rootKind == "linked" && OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("dev-images");
        var contentSite = rootKind == "local" ? root : CreateSiteRoot("dev-external-images");
        var directory = Path.Combine(contentSite, "content");
        if (rootKind == "linked")
        {
            var link = Path.Combine(root, "linked-content");
            Directory.CreateSymbolicLink(link, directory);
            directory = link;
        }
        await WritePostAsync(contentSite, "stable", "Image", "![image](source.png)");
        await WritePostAsync(contentSite, "changing", "Other image", "![image](source.png)");
        var source = Path.Combine(contentSite, "content", "source.png");
        TestImages.WritePng(source, 32, 32, SKColors.Red);
        var info = new SiteInfo { Name = "Images", BaseUrl = new Uri("https://example.com" + basePath) };
        var publishingBuilder = CreateBuilder(root, directory: directory);
        publishingBuilder.UseSiteInfo(info);
        await using (var publishing = publishingBuilder.BuildSite()) { await publishing.PublishAsync("dist"); }
        var before = DirectorySnapshot.Read(Path.Combine(root, ".kiji", "cache"));
        var builder = CreateBuilder(root, directory: directory, serve: true);
        builder.UseSiteInfo(info);
        await using var app = builder.BuildSite();
        await using (var served = await app.ServeAsync())
        {
            var first = ImageSource(await served.Client.GetStringAsync(basePath + "md/stable/"));
            Assert.StartsWith(basePath + "_images/", first, StringComparison.Ordinal);
            Assert.Equal(first, ImageSource(await served.Client.GetStringAsync(basePath + "md/changing/")));
            var original = await served.Client.GetByteArrayAsync(first);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var socket = await served.ConnectReloadAsync(timeout.Token);
            async Task<string> ReloadedImageAsync(string previous)
            {
                while (true)
                {
                    await socket.ReceiveAsync(new byte[64], timeout.Token);
                    using var response = await served.Client.GetAsync(basePath + "md/stable/", timeout.Token);
                    var image = ImageSource(await response.Content.ReadAsStringAsync(timeout.Token));
                    if (response.StatusCode == HttpStatusCode.OK && image != previous) { return image; }
                }
            }
            TestImages.WritePng(source, 32, 32, SKColors.Blue);
            var updated = await ReloadedImageAsync(first);
            Assert.Equal(updated, ImageSource(await served.Client.GetStringAsync(basePath + "md/changing/")));
            var updatedBytes = await served.Client.GetByteArrayAsync(updated);
            Assert.NotEqual(original, updatedBytes);

            File.Move(source, Path.Combine(contentSite, "content", "renamed.png"));
            await WritePostAsync(contentSite, "stable", "Image", "![image](renamed.png)");
            await WritePostAsync(contentSite, "changing", "Other image", "![image](renamed.png)");
            var renamed = await ReloadedImageAsync(updated);
            Assert.Equal(renamed, ImageSource(await served.Client.GetStringAsync(basePath + "md/changing/")));
            Assert.Equal(updatedBytes, await served.Client.GetByteArrayAsync(renamed));
            await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, null, timeout.Token);
        }
        before.AssertMatches(Path.Combine(root, ".kiji", "cache"));
        foreach (var (path, entry) in before.Files)
        {
            Assert.Equal(entry.LastWriteTimeUtc, File.GetLastWriteTimeUtc(Path.Combine(root, ".kiji", "cache", path)));
        }
    }

    [Fact]
    public async Task DevelopmentContent_FollowsARetargetedLinkAndAReplacedTarget()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("dev-linked-content");
        var link = Path.Combine(root, "linked-content");
        Directory.CreateSymbolicLink(link, Path.Combine(CreateSiteRoot("original-content"), "content"));
        await using var app = CreateBuilder(root, directory: link, serve: true).BuildSite();
        await using var served = await app.ServeAsync();
        Assert.Contains("Stable body.", await served.Client.GetStringAsync("/md/stable/"), StringComparison.Ordinal);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        using var socket = await served.ConnectReloadAsync(timeout.Token);
        async Task<HttpStatusCode> ReloadedStatusAsync(string text)
        {
            while (true)
            {
                await socket.ReceiveAsync(new byte[64], timeout.Token);
                using var response = await served.Client.GetAsync("/md/stable/", timeout.Token);
                var body = await response.Content.ReadAsStringAsync(timeout.Token);
                if (body.Contains(text, StringComparison.Ordinal)) { return response.StatusCode; }
            }
        }

        var replacement = CreateSiteRoot("retargeted-content");
        var target = Path.Combine(replacement, "content");
        TestImages.WritePng(Path.Combine(target, "source.png"), 32, 32, SKColors.Red);
        await WritePostAsync(replacement, "stable", "Retargeted", "Retargeted body.\n\n![image](source.png)");
        Directory.Delete(link);
        Directory.CreateSymbolicLink(link, target);
        Assert.Equal(HttpStatusCode.OK, await ReloadedStatusAsync("Retargeted body."));
        await WritePostAsync(replacement, "stable", "Retargeted edit", "Retargeted edit body.\n\n![image](source.png)");
        Assert.Equal(HttpStatusCode.OK, await ReloadedStatusAsync("Retargeted edit body."));

        Directory.Move(target, Path.Combine(replacement, "old-content"));
        Assert.Equal(HttpStatusCode.InternalServerError, await ReloadedStatusAsync("Contents directory not found"));
        Directory.CreateDirectory(target);
        TestImages.WritePng(Path.Combine(target, "source.png"), 32, 32, SKColors.Red);
        await WritePostAsync(replacement, "stable", "Replaced target", "Replaced target body.\n\n![image](source.png)");
        Assert.Equal(HttpStatusCode.OK, await ReloadedStatusAsync("Replaced target body."));
        await WritePostAsync(replacement, "stable", "Replaced target edit", "Replaced target edit body.\n\n![image](source.png)");
        Assert.Equal(HttpStatusCode.OK, await ReloadedStatusAsync("Replaced target edit body."));
    }

    private static string ImageSource(string html) =>
        System.Text.RegularExpressions.Regex.Match(html, "src=\"([^\"]+)\"").Groups[1].Value;
}

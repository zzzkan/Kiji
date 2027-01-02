using Kiji.Feeds;
using Kiji.Images;
using Kiji.Markdown;
using Kiji.Paths;
using Kiji.Sitemaps;
using Kiji.Tests.TestSite;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace Kiji.Tests;

public sealed class StaticSiteGenerationRuntimeTests : IDisposable
{
    private readonly string _testDir = Directory.CreateTempSubdirectory("kiji-static-site-generation-runtime-").FullName;
    private readonly string _contentsDir;
    private readonly string _outputDir;

    public StaticSiteGenerationRuntimeTests()
    {
        _contentsDir = Path.Combine(_testDir, "content");
        _outputDir = Path.Combine(_testDir, "output");

        Directory.CreateDirectory(_contentsDir);
        Directory.CreateDirectory(_outputDir);
    }

    public void Dispose() => Directory.Delete(_testDir, recursive: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishAsync_NavigationFailsNamingThePageWithoutPublishingIt(bool refresh)
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_testDir), outputPath: _outputDir);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfoWithBasePath());
        void Navigate(NavigationManager navigation)
        {
            if (refresh)
            {
                navigation.Refresh();
            }
            else
            {
                navigation.NavigateTo("target/");
            }
        }
        builder.AddPageParameters<NavigationTestPage>(_ => [new { Id = "original", Navigate = (Action<NavigationManager>)Navigate }]);

        await using var app = builder.BuildSite();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => app.PublishAsync(_outputDir));
        var exception = Assert.IsType<NotSupportedException>(failure.InnerException);

        Assert.Contains("'/navigation/original/'", failure.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(NavigationTestPage).FullName!, failure.Message, StringComparison.Ordinal);
        Assert.Contains("NavigationManager", exception.Message, StringComparison.Ordinal);
        Assert.Contains("static rendering", exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_outputDir, "navigation", "original", "index.html")));
    }

    [Fact]
    public async Task PublishAsync_NotFoundFailsNamingThePageWithoutPublishingIt()
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_testDir), outputPath: _outputDir);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfoWithBasePath());
        builder.AddPageParameters<NavigationTestPage>(_ =>
            [new { Id = "missing", Navigate = (Action<NavigationManager>)(static navigation => navigation.NotFound()) }]);

        await using var app = builder.BuildSite();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => app.PublishAsync(_outputDir));
        var exception = Assert.IsType<NotSupportedException>(failure.InnerException);

        Assert.Contains("NotFound", exception.Message, StringComparison.Ordinal);
        Assert.Contains("/navigation/missing/", exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_outputDir, "navigation", "missing", "index.html")));
    }

    [Fact]
    public async Task PublishAsync_WritesDynamicBlogAndTagPagesAndFeed()
    {
        var builder = TestSiteFactory.CreateSite(_testDir, TestSitePaths.StaticDirectory, _outputDir);

        IReadOnlyList<Post> items =
        [
            new("hello-world", "Hello World", "Hello world description", new(2026, 3, 18, 0, 0, 0, TimeSpan.Zero),
                "C Sharp Basics", "Testing"),
            new("other-post", "Other Post", "Other post description", new(2026, 3, 17, 0, 0, 0, TimeSpan.Zero), "DotNet"),
        ];
        builder.RegisterContent<Post>(_ => [.. items.Select(post => (post.Id, post, Digest: (string?)null))]);
        TestArticleContents.MapSite(builder);

        builder.AddRssFeed(static services => services.GetRequiredService<ContentCollection<Post>>()
            .OrderByDescending(static post => post.CreatedAt)
            .Select(static post => new FeedItem(
                post.Title, post.Description, post.CreatedAt, RelativePath: $"blog/{post.Slug}/")));
        builder.AddSitemap();

        await using var app = builder.BuildSite();
        await app.PublishAsync(_outputDir);

        var blogHtml = await File.ReadAllTextAsync(Path.Combine(_outputDir, "blog", "hello-world", "index.html"));
        Assert.StartsWith("<!doctype html>", blogHtml, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"ja\">", blogHtml, StringComparison.Ordinal);
        Assert.Contains("<meta charset=\"utf-8\"", blogHtml, StringComparison.Ordinal);
        Assert.Contains("<title>Hello World - zzzkan.me</title>", blogHtml, StringComparison.Ordinal);
        Assert.Contains("<link rel=\"canonical\" href=\"https://example.com/blog/hello-world/\"", blogHtml, StringComparison.Ordinal);
        Assert.Contains("<h1>Hello World</h1>", blogHtml, StringComparison.Ordinal);
        Assert.Contains("<p>Hello World</p>", blogHtml, StringComparison.Ordinal);
        Assert.Contains("C Sharp Basics", blogHtml, StringComparison.Ordinal);

        var tagHtml = await File.ReadAllTextAsync(Path.Combine(_outputDir, "tags", "c-sharp-basics", "index.html"));
        Assert.Contains("<title>Tag: C Sharp Basics - zzzkan.me</title>", tagHtml, StringComparison.Ordinal);
        Assert.Contains("<link rel=\"canonical\" href=\"https://example.com/tags/c-sharp-basics/\"", tagHtml, StringComparison.Ordinal);
        Assert.Contains("<h1>Tag: C Sharp Basics</h1>", tagHtml, StringComparison.Ordinal);
        Assert.Contains("Hello World", tagHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("Other Post", tagHtml, StringComparison.Ordinal);

        var notFoundHtml = await File.ReadAllTextAsync(Path.Combine(_outputDir, "404.html"));
        Assert.Contains("<h1>404</h1>", notFoundHtml, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_outputDir, "not-found", "index.html")));

        var sitemapXml = await File.ReadAllTextAsync(Path.Combine(_outputDir, "sitemap.xml"));
        Assert.Contains("https://example.com/blog/hello-world/", sitemapXml, StringComparison.Ordinal);
        Assert.DoesNotContain("404.html", sitemapXml, StringComparison.Ordinal);

        var feedXml = await File.ReadAllTextAsync(Path.Combine(_outputDir, "feed.xml"));
        Assert.Contains("<title>Hello World</title>", feedXml, StringComparison.Ordinal);
        Assert.Contains("https://example.com/blog/hello-world/", feedXml, StringComparison.Ordinal);
        Assert.True(
            feedXml.IndexOf("Hello World", StringComparison.Ordinal) < feedXml.IndexOf("Other Post", StringComparison.Ordinal));
    }

    [Fact]
    public async Task PublishAsync_FeedRunsAfterEarlierArtifacts()
    {
        var builder = TestSiteFactory.CreateSite(_testDir, TestSitePaths.StaticDirectory, _outputDir);
        builder.RegisterContent<Post>(_ => []);
        TestArticleContents.MapSite(builder);

        var title = "not prepared";
        builder.AddArtifact("prepare.txt", async (output, _, ct) =>
        {
            await Task.Delay(50, ct);
            title = "prepared";
            await output.WriteAsync("ok"u8.ToArray(), ct);
        });
        builder.AddRssFeed(_ => [new FeedItem(title, "Description", DateTimeOffset.UnixEpoch, "")]);

        await using var app = builder.BuildSite();
        await app.PublishAsync(_outputDir);

        var feedXml = await File.ReadAllTextAsync(Path.Combine(_outputDir, "feed.xml"));
        Assert.Contains("<title>prepared</title>", feedXml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishAsync_MarkdownImages_SharedOutputAndRootRelativeUrls()
    {
        var postDir = Path.Combine(_contentsDir, "hello");
        Directory.CreateDirectory(Path.Combine(postDir, "images"));
        await File.WriteAllTextAsync(
            Path.Combine(postDir, "hello-world.md"),
            """
            ---
            title: Hello World
            createdAt: 2026-03-18
            ---

            ![Beside](photo.png)

            ![Nested](./images/nested.png)
            """);
        TestImages.WritePng(Path.Combine(postDir, "photo.png"), 800, 600, SKColors.Red);
        TestImages.WritePng(Path.Combine(postDir, "images", "nested.png"), 400, 300, SKColors.Red);

        var builder = TestSiteFactory.CreateSite(_testDir, TestSitePaths.StaticDirectory, _outputDir);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfoWithBasePath());

        builder.AddMarkdownContent<FrontMatter>();
        builder.RegisterContent<Post>(static _ => []);
        TestArticleContents.MapSite(builder);
        builder.AddPageParameters<MarkdownPostTestPage>(TestArticleContents.MarkdownPages);

        await using var app = builder.BuildSite();
        await app.PublishAsync(_outputDir);

        var pageDir = Path.Combine(_outputDir, "md", "hello-world");
        var html = await File.ReadAllTextAsync(Path.Combine(pageDir, "index.html"));

        Assert.DoesNotContain("<base", html, StringComparison.OrdinalIgnoreCase);
        var home = await File.ReadAllTextAsync(Path.Combine(_outputDir, "index.html"));
        Assert.Contains("href=\"/kiji/css/app.css\"", home, StringComparison.Ordinal);
        Assert.Contains("href=\"https://example.com/kiji/\"", home, StringComparison.Ordinal);

        Assert.Contains("src=\"/kiji/_images/", html, StringComparison.Ordinal);
        var variants = Directory.GetFiles(Path.Combine(_outputDir, "_images"), "*.webp", SearchOption.AllDirectories);
        Assert.Contains(variants, path => Path.GetFileName(path).StartsWith("photo.png.", StringComparison.Ordinal));
        Assert.Contains(variants, path => Path.GetFileName(path).StartsWith("nested.png.", StringComparison.Ordinal));
        Assert.All(variants, path => Assert.Contains(
            "/kiji/" + Path.GetRelativePath(_outputDir, path).Replace('\\', '/'), html, StringComparison.Ordinal));
        Assert.Empty(Directory.GetFiles(pageDir, "*.webp", SearchOption.AllDirectories));

        var imageCacheDir = Path.Combine(_testDir, ".kiji", "cache", "images");
        Assert.NotEmpty(Directory.GetFiles(imageCacheDir, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task PublishAsync_ChangedImageSettings_ReplaceReusedVariants()
    {
        await File.WriteAllTextAsync(Path.Combine(_contentsDir, "photos.md"), "---\ntitle: Photos\n---\n\n![Photo](photo.png)\n");
        TestImages.WritePng(Path.Combine(_contentsDir, "photo.png"), 1400, 700, SKColors.Red);
        var pageDir = Path.Combine(_outputDir, "md", "photos");

        async Task<string> PublishAsync(Action<ImageProcessorOptions>? configure = null)
        {
            var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_testDir), outputPath: _outputDir);
            builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
            if (configure is not null) { builder.Services.Configure(configure); }
            builder.AddMarkdownContent<FrontMatter>();
            builder.AddPageParameters<MarkdownPostTestPage>(TestArticleContents.MarkdownPages);
            await using var app = builder.BuildSite();
            await app.PublishAsync(_outputDir);
            return await File.ReadAllTextAsync(Path.Combine(pageDir, "index.html"));
        }

        var original = await PublishAsync();
        Assert.Contains(" 1280w", original, StringComparison.Ordinal);
        Assert.Equal(5, Directory.GetFiles(Path.Combine(_outputDir, "_images"), "photo.png.*.webp", SearchOption.AllDirectories).Length);

        var configured = await PublishAsync(static options => { options.Widths = [480]; options.MaxWidth = 900; });
        Assert.Contains(" 480w, ", configured, StringComparison.Ordinal);
        Assert.Contains(" 900w\"", configured, StringComparison.Ordinal);
        Assert.DoesNotContain(" 1280w", configured, StringComparison.Ordinal);
        Assert.Equal(["480w", "900w"], Directory.GetFiles(Path.Combine(_outputDir, "_images"), "photo.png.*.webp", SearchOption.AllDirectories)
            .Select(static file => Path.GetFileNameWithoutExtension(file).Split('.')[^1]).Order(StringComparer.Ordinal));
    }
}

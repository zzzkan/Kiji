using System.Text;
using Kiji.Paths;
using Kiji.Sitemaps;
using Kiji.Tests.TestSite;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Tests;

public sealed class SiteArtifactTests : IDisposable
{
    private readonly string _testDir;
    private readonly string _contentsDir;
    private readonly string _outputDir;

    public SiteArtifactTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"SiteArtifactTests_{Guid.NewGuid():N}");
        _contentsDir = Path.Combine(_testDir, "content");
        _outputDir = Path.Combine(_testDir, "stage", "output");

        Directory.CreateDirectory(_contentsDir);
        Directory.CreateDirectory(_outputDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            Directory.Delete(_testDir, recursive: true);
        }
    }

    private sealed class RecordingArtifact(string outputRelativePath)
    {
        public string OutputRelativePath { get; } = outputRelativePath;

        public SiteOutputContext? ObservedContext { get; private set; }

        public void Register(HostApplicationBuilder builder) => builder.AddArtifact(OutputRelativePath, WriteAsync);

        public async Task WriteAsync(Stream output, SiteOutputContext context, CancellationToken cancellationToken)
        {
            ObservedContext = context;
            await output.WriteAsync(Encoding.UTF8.GetBytes($"artifact from {context.Site.Name}"), cancellationToken);
        }
    }

    private async Task PublishArtifactAsync(string path)
    {
        var builder = await CreateBuilderAsync(new RecordingArtifact(path));
        await using var app = builder.BuildSite();
        await app.PublishAsync(_outputDir);
    }

    [Theory]
    [InlineData("archive", "archive/2026/post.txt")]
    [InlineData("archive/2026/post.txt", "archive")]
    public async Task Republish_ReplacesAnArtifactWithADirectoryOrTheReverse(string before, string after)
    {
        await PublishArtifactAsync(before);
        await PublishArtifactAsync(after);

        Assert.Equal("artifact from zzzkan.me", await File.ReadAllTextAsync(Path.Combine(_outputDir, after)));
    }

    [Fact]
    public async Task Republish_AfterAFailedShapeChange_RefusesItsLeftoverOutput()
    {
        await PublishArtifactAsync("archive");
        var builder = await CreateBuilderAsync(new RecordingArtifact("archive/post.txt"));
        builder.AddArtifact("failing.txt", static (_, _, _) => throw new InvalidOperationException("Artifact failed."));
        await using (var failing = builder.BuildSite())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => failing.PublishAsync(_outputDir));
        }

        await Assert.ThrowsAsync<InvalidOperationException>(() => PublishArtifactAsync("archive"));

        Assert.True(File.Exists(Path.Combine(_outputDir, "archive", "post.txt")));
    }

    [Fact]
    public async Task Republish_DoesNotRemoveAnUnownedFileInABlockingDirectory()
    {
        await PublishArtifactAsync("archive/post.txt");
        var source = Path.Combine(_outputDir, "archive", "About.razor");
        await File.WriteAllTextAsync(source, "source");

        await Assert.ThrowsAsync<InvalidOperationException>(() => PublishArtifactAsync("archive"));

        Assert.Equal("source", await File.ReadAllTextAsync(source));
        Assert.True(File.Exists(Path.Combine(_outputDir, "archive", "post.txt")));
    }

    [Theory]
    [InlineData("stage")]
    [InlineData("stage/output")]
    [InlineData("stage/output/site")]
    public async Task Republish_DoesNotFollowALinkToAnOldArtifact(string linkPath)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        await PublishArtifactAsync("site/archive");
        var link = Path.Combine(_testDir, linkPath);
        Directory.Move(link, Path.Combine(_testDir, "original"));
        var outside = Path.Combine(_testDir, "outside");
        var source = Path.Combine(outside, Path.GetRelativePath(link, Path.Combine(_outputDir, "site", "archive")));
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "source");
        Directory.CreateSymbolicLink(link, outside);

        await Assert.ThrowsAsync<InvalidOperationException>(() => PublishArtifactAsync("site/archive/post.txt"));

        Assert.Equal("source", await File.ReadAllTextAsync(source));
    }

    [Fact]
    public async Task PublishAsync_WritesArtifact_AndExposesPagesAndRouteResolution()
    {
        var artifact = new RecordingArtifact("meta/info.txt");
        var builder = await CreateBuilderAsync(artifact);
        builder.AddPageParameters<MirrorPostPage>(static services => services.GetRequiredService<ContentCollection<Post>>()
            .Select(static post => new { post.Slug, ContentKey = post.Id }));
        builder.AddSitemap("seo/sitemap.xml", ["mirror/hello-world/"]);

        await using var app = builder.BuildSite();
        await app.PublishAsync(_outputDir);

        var written = await File.ReadAllTextAsync(Path.Combine(_outputDir, "meta", "info.txt"));
        Assert.Equal("artifact from zzzkan.me", written);

        Assert.True(File.Exists(Path.Combine(_outputDir, "mirror", "hello-world", "index.html")));
        var sitemap = await File.ReadAllTextAsync(Path.Combine(_outputDir, "seo", "sitemap.xml"));
        Assert.DoesNotContain("/mirror/hello-world/", sitemap, StringComparison.Ordinal);
        Assert.Contains("/blog/hello-world/", sitemap, StringComparison.Ordinal);
        Assert.DoesNotContain("404.html", sitemap, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(_outputDir, "404.html")));
        var context = artifact.ObservedContext!;
        var page = Assert.Single(context.Pages, static page => page.RelativePath == "blog/hello-world/");
        Assert.Equal("blog/hello-world/index.html", page.OutputRelativePath);
        Assert.DoesNotContain(context.Pages, static page => page.OutputRelativePath == "404.html");
    }

    [Fact]
    public async Task PublishAsync_ArtifactPathEscapingOutputDirectory_Throws()
    {
        var artifact = new RecordingArtifact(Path.Combine("..", "evil.txt"));
        var builder = await CreateBuilderAsync(artifact);

        await using var app = builder.BuildSite();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => app.PublishAsync(_outputDir));

        Assert.Contains("escapes the output directory", exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(_testDir, "evil.txt")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishAsync_IncompleteArtifactWrite_PreservesPreviousFileAndAllowsRetry(bool cancel)
    {
        var builder = await CreateBuilderAsync([], staticPath: null);
        using var cancellation = new CancellationTokenSource();
        var text = "original";
        builder.AddArtifact("meta/state.txt", async (output, _, token) =>
        {
            await output.WriteAsync(Encoding.UTF8.GetBytes(text), token);
            if (text != "partial") { return; }
            if (!cancel) { throw new IOException("Artifact failed."); }
            cancellation.Cancel();
        });
        await using var app = builder.BuildSite();
        await app.PublishAsync(_outputDir);

        text = "partial";
        if (cancel)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.PublishAsync(_outputDir, cancellation.Token));
        }
        else
        {
            await Assert.ThrowsAsync<IOException>(() => app.PublishAsync(_outputDir));
        }

        var directory = Path.Combine(_outputDir, "meta");
        var path = Path.Combine(directory, "state.txt");
        Assert.Equal("original", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(directory));

        text = "replacement";
        await app.PublishAsync(_outputDir);
        Assert.Equal("replacement", await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData(32)]
    [InlineData(2 * 1024 * 1024)]
    public async Task PublishAsync_RegeneratesBufferedArtifacts_PreservingOnlyUnchangedOutput(int length)
    {
        var builder = await CreateBuilderAsync([], staticPath: null);
        var writes = 0;
        var original = new string('a', length);
        var text = original;
        var fail = false;
        builder.AddArtifact("meta/state.txt", async (output, _, token) =>
        {
            writes++;
            await output.WriteAsync(Encoding.UTF8.GetBytes(text), token);
            if (fail) { throw new IOException("Artifact failed."); }
        }, preserveUnchangedOutput: true);
        var path = Path.Combine(_outputDir, "meta", "state.txt");
        await using var app = builder.BuildSite();
        await app.PublishAsync(_outputDir);
        var stamp = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);
        await app.PublishAsync(_outputDir);
        Assert.Equal(2, writes);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));

        text = new string('b', length);
        var changed = text;
        await app.PublishAsync(_outputDir);
        Assert.Equal(text, await File.ReadAllTextAsync(path));
        Assert.NotEqual(stamp, File.GetLastWriteTimeUtc(path));

        fail = true;
        text = original;
        await Assert.ThrowsAsync<IOException>(() => app.PublishAsync(_outputDir));
        Assert.Equal(4, writes);
        fail = false;
        Assert.Equal(changed, await File.ReadAllTextAsync(path));
        text = changed;
        await app.PublishAsync(_outputDir);
        Assert.Equal(changed, await File.ReadAllTextAsync(path));
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));
    }

    [Fact]
    public async Task PublishAsync_ArtifactPathCollidingWithGeneratedPage_Throws()
    {
        var artifact = new RecordingArtifact(Path.Combine("blog", "hello-world", "index.html"));
        var builder = await CreateBuilderAsync(artifact);

        await using var app = builder.BuildSite();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => app.PublishAsync(_outputDir));

        Assert.Contains("collides with a generated page output path", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishAsync_ArtifactPathCollidingWithStaticFile_Throws()
    {
        var staticDir = Path.Combine(_testDir, "static");
        Directory.CreateDirectory(staticDir);
        await File.WriteAllTextAsync(Path.Combine(staticDir, "feed.xml"), "static");

        var artifact = new RecordingArtifact("feed.xml");
        var builder = await CreateBuilderAsync([artifact], staticDir);

        await using var app = builder.BuildSite();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => app.PublishAsync(_outputDir));

        Assert.Contains("collides with a static file output path", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishAsync_DuplicateArtifactPath_Throws()
    {
        var first = new RecordingArtifact(Path.Combine("meta", "info.txt"));
        var second = new RecordingArtifact(Path.Combine("meta", "info.txt"));
        var builder = await CreateBuilderAsync([first, second], staticPath: null);

        await using var app = builder.BuildSite();
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => app.PublishAsync(_outputDir));

        Assert.Contains("collides with another artifact output path", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PublishAsync_PassesCancellationToArtifactWriter()
    {
        var builder = await CreateBuilderAsync([],
            staticPath: null);
        using var cancellation = new CancellationTokenSource();
        var observed = false;
        builder.AddArtifact("cancel.txt", (_, _, token) =>
        {
            observed = true;
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });

        await using var app = builder.BuildSite();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => app.PublishAsync(_outputDir, cancellation.Token));
        Assert.True(observed);
    }

    private async Task<HostApplicationBuilder> CreateBuilderAsync(RecordingArtifact artifact)
    {
        return await CreateBuilderAsync([artifact], staticPath: null);
    }

    private async Task<HostApplicationBuilder> CreateBuilderAsync(IReadOnlyList<RecordingArtifact> artifacts, string? staticPath)
    {
        return await CreateBuilderCoreAsync(artifacts, staticPath);
    }

    private async Task<HostApplicationBuilder> CreateBuilderCoreAsync(
        IReadOnlyList<RecordingArtifact> artifacts,
        string? staticPath)
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_testDir, Path.Combine(_testDir, "obj", "site")), outputPath: _outputDir);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        TestSiteAssets.Bind(builder.GetSitePaths(), staticPath ?? TestSitePaths.StaticDirectory);

        builder.RegisterContent<Post>(static _ =>
        [
            ("hello-world.md", TestArticleContents.CreatePost(
                "hello-world",
                "Hello World",
                "Hello world description",
                new DateOnly(2026, 3, 18),
                null,
                "Testing"), null),
        ]);
        TestArticleContents.MapSite(builder);
        foreach (var artifact in artifacts)
        {
            artifact.Register(builder);
        }

        await Task.CompletedTask;
        return builder;
    }
}

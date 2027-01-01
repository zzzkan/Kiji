using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Sitemaps.Tests;

public sealed class SitemapsTests
{
    private static SiteOutputContext CreateContext(IReadOnlyList<SitePageInfo> pages, string baseUrl = "https://example.com")
    {
        var site = new SiteInfo
        {
            BaseUrl = new Uri(baseUrl),
            Name = "Example Site",
        };

        return new SiteOutputContext(site, pages, new ServiceCollection().BuildServiceProvider());
    }

    private static async Task<string[]> WriteLocationsAsync(
        SiteOutputContext context,
        IEnumerable<string>? excludedPaths = null)
    {
        using var stream = new MemoryStream();
        var artifact = new SitemapArtifact(excludedPaths: excludedPaths);
        await artifact.WriteAsync(stream, context, CancellationToken.None);

        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
        return [.. XDocument.Parse(System.Text.Encoding.UTF8.GetString(stream.ToArray())).Root!
            .Elements(ns + "url")
            .Select(url => url.Element(ns + "loc")!.Value)];
    }

    [Fact]
    public async Task WriteAsync_ListsPagesSorted()
    {
        var context = CreateContext([
            new SitePageInfo("blog/zebra/", "blog/zebra/index.html"),
            new SitePageInfo("", "index.html"),
            new SitePageInfo("blog/alpha/", "blog/alpha/index.html"),
        ], "https://example.com/kiji/");

        var locations = await WriteLocationsAsync(context);

        Assert.Equal(
            [
                "https://example.com/kiji/",
                "https://example.com/kiji/blog/alpha/",
                "https://example.com/kiji/blog/zebra/",
            ],
            locations);
    }

    [Theory]
    [InlineData("preview/")]
    [InlineData("/preview/")]
    [InlineData("preview/", "/preview/")]
    public async Task WriteAsync_ExcludesConfiguredPaths(params string[] excludedPaths)
    {
        var context = CreateContext([
            new SitePageInfo("", "index.html"),
            new SitePageInfo("preview/", "preview/index.html"),
            new SitePageInfo("public/", "public/index.html"),
        ]);

        var locations = await WriteLocationsAsync(context, excludedPaths);

        Assert.Equal(["https://example.com/", "https://example.com/public/"], locations);
    }

    [Fact]
    public async Task WriteAsync_ExcludesPagesWithEncodedRouteValues_InEitherSpelling()
    {
        var context = CreateContext([
            new SitePageInfo("posts/%E6%97%A5%E6%9C%AC%E8%AA%9E/", "posts/日本語/index.html"),
            new SitePageInfo("posts/my%20post/", "posts/my post/index.html"),
            new SitePageInfo("下書き/", "下書き/index.html"),
            new SitePageInfo("posts/Q%26A/", "posts/Q&A/index.html"),
            new SitePageInfo("posts/100%25%20%281%29/", "posts/100% (1)/index.html"),
            new SitePageInfo("posts/a%2Fb/", "posts/a/b/index.html"),
            new SitePageInfo("posts/a/b/", "posts/a/b/index.html"),
        ], "https://example.com/kiji/");

        var locations = await WriteLocationsAsync(context,
            ["posts/日本語/", "posts/my%20post/", "%E4%B8%8B%E6%9B%B8%E3%81%8D/", "posts/a/b/", "posts/Q&A/", "posts/100% (1)/"]);

        Assert.Equal(["https://example.com/kiji/posts/a%2Fb/"], locations);
    }

    [Theory]
    [InlineData("typo/")]
    [InlineData("preview")]
    [InlineData("preview/draft/")]
    public async Task WriteAsync_ExcludedPathWithoutPage_FailsNamingThePath(string excludedPath)
    {
        var context = CreateContext([new SitePageInfo("", "index.html"), new SitePageInfo("preview/", "preview/index.html")]);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => WriteLocationsAsync(context, ["preview/", excludedPath]));

        Assert.Contains($"'{excludedPath}'", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("preview/?draft=true")]
    [InlineData("preview/#top")]
    [InlineData("//example.org/preview/")]
    [InlineData("preview/../internal/")]
    [InlineData(" preview/")]
    public void Constructor_RejectsInvalidExcludedPath(string path)
    {
        var exception = Assert.Throws<ArgumentException>(() => new SitemapArtifact(excludedPaths: [path]));
        Assert.Equal("excludedPaths", exception.ParamName);
    }
}

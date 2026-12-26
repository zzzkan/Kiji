using System.Xml.Linq;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Feeds.Tests;

public sealed class FeedsTests
{
    private static SiteOutputContext CreateContext(
        string siteName = "Example Site",
        string siteDescription = "An example site",
        string baseUrl = "https://example.com",
        params string[] pages)
    {
        var site = new SiteInfo
        {
            BaseUrl = new Uri(baseUrl),
            Name = siteName,
            Description = siteDescription,
            Language = "ja",
        };

        return new SiteOutputContext(site, [.. pages.Select(static page => new SitePageInfo(page, page + "index.html"))],
            new ServiceCollection().BuildServiceProvider());
    }

    private static async Task<string> WriteFeedAsync(RssFeedArtifact artifact, SiteOutputContext context)
    {
        using var stream = new MemoryStream();
        await artifact.WriteAsync(stream, context, CancellationToken.None);
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    [Fact]
    public async Task WriteAsync_ProducesWellFormedRssWithChannelMetadata()
    {
        var artifact = new RssFeedArtifact(static _ =>
        [
            new FeedItem("Hello & <World>", "First <post> & more", new DateTimeOffset(2026, 3, 18, 9, 30, 0, TimeSpan.FromMinutes(330)), "blog/hello/"),
            new FeedItem("Later", "Second", new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero), "blog/later/"),
        ], "feed.xml");

        var document = XDocument.Parse(await WriteFeedAsync(artifact, CreateContext(siteName: "Example & <Site>", baseUrl: "https://example.com/kiji/", pages: ["blog/hello/", "blog/later/"])));

        var channel = document.Root!.Element("channel")!;
        Assert.Equal("Example & <Site>", channel.Element("title")!.Value);
        Assert.Equal("https://example.com/kiji/", channel.Element("link")!.Value);
        Assert.Equal("An example site", channel.Element("description")!.Value);
        Assert.Equal("ja", channel.Element("language")!.Value);

        var items = channel.Elements("item").ToArray();
        Assert.Equal(["Hello & <World>", "Later"], items.Select(item => item.Element("title")!.Value));
        var item = items[0];
        Assert.Equal("First <post> & more", item.Element("description")!.Value);
        XNamespace atom = "http://www.w3.org/2005/Atom";
        Assert.Equal("https://example.com/kiji/feed.xml", channel.Element(atom + "link")!.Attribute("href")!.Value);
        Assert.Equal("Hello & <World>", item.Element("title")!.Value);
        Assert.Equal("https://example.com/kiji/blog/hello/", item.Element("link")!.Value);
        Assert.Equal("https://example.com/kiji/blog/hello/", item.Element("guid")!.Value);
        Assert.Equal("Wed, 18 Mar 2026 04:00:00 GMT", item.Element("pubDate")!.Value);
    }

    [Fact]
    public async Task WriteAsync_LargeFeed_WritesInBoundedChunks()
    {
        var description = new string('x', 4096);
        var artifact = new RssFeedArtifact(_ => Enumerable.Range(0, 500)
            .Select(i => new FeedItem($"Post {i}", description, DateTimeOffset.UnixEpoch, $"blog/{i}/")), "feed.xml");

        using var output = new WriteSizeRecordingStream();
        await artifact.WriteAsync(output, CreateContext(pages: [.. Enumerable.Range(0, 500).Select(static i => $"blog/{i}/")]), CancellationToken.None);

        Assert.True(output.Length > 1024 * 1024);
        Assert.True(output.LargestWrite <= 128 * 1024, $"Largest write: {output.LargestWrite} bytes.");
        output.Position = 0;
        var titles = XDocument.Load(output).Root!.Element("channel")!.Elements("item")
            .Select(static item => item.Element("title")!.Value);
        Assert.Equal(Enumerable.Range(0, 500).Select(static i => $"Post {i}"), titles);
    }

    [Theory]
    [InlineData("rss/all.xml", "rss/all.xml")]
    [InlineData("rss/archive 2/news%20#ja.xml", "rss/archive%202/news%2520%23ja.xml")]
    public async Task WriteAsync_CustomPath_SetsAtomSelfLink(string outputPath, string expectedPath)
    {
        var artifact = new RssFeedArtifact(static _ => [], outputRelativePath: outputPath);

        var document = XDocument.Parse(await WriteFeedAsync(artifact, CreateContext(baseUrl: "https://example.com/kiji/")));

        XNamespace atom = "http://www.w3.org/2005/Atom";
        var selfLink = document.Root!.Element("channel")!.Element(atom + "link")!;
        Assert.Equal("https://example.com/kiji/" + expectedPath, selfLink.Attribute("href")!.Value);
    }

    [Fact]
    public async Task WriteAsync_RootItem_UsesBaseUrl()
    {
        var artifact = new RssFeedArtifact(static _ =>
        [
            new FeedItem("Home", "Site home", DateTimeOffset.UnixEpoch, ""),
        ], "feed.xml");
        var document = XDocument.Parse(await WriteFeedAsync(artifact, CreateContext(baseUrl: "https://example.com/kiji/", pages: [""])));

        var item = Assert.Single(document.Root!.Element("channel")!.Elements("item"));
        Assert.Equal("https://example.com/kiji/", item.Element("link")!.Value);
        Assert.Equal("https://example.com/kiji/", item.Element("guid")!.Value);
    }

    [Theory]
    [InlineData("/blog/post/", "blog/post/")]
    [InlineData("blog/post/?draft=true", "blog/post/?draft=true")]
    [InlineData("/blog/post/#comments", "blog/post/#comments")]
    [InlineData("/", "")]
    public async Task FeedItem_AcceptsWhatResolveUrlAccepts(string path, string expectedPath)
    {
        var item = new FeedItem("Post", "Description", DateTimeOffset.UnixEpoch, path);
        var artifact = new RssFeedArtifact(_ => [item], "feed.xml");
        var context = CreateContext(baseUrl: "https://example.com/kiji/", pages: ["", "blog/post/"]);

        var document = XDocument.Parse(await WriteFeedAsync(artifact, context));

        Assert.Equal(expectedPath, item.RelativePath);
        var link = Assert.Single(document.Root!.Element("channel")!.Elements("item")).Element("link")!.Value;
        Assert.Equal(context.Site.ResolveUrl(path).AbsoluteUri, link);
    }

    [Theory]
    [InlineData("https://example.com/blog/post/")]
    [InlineData("//example.org/blog/post/")]
    [InlineData("?draft=true")]
    [InlineData("blog\\post\\")]
    [InlineData("blog/../post/")]
    [InlineData(" blog/post/")]
    [InlineData("blog/a%5Cb/")]
    public void FeedItem_RejectsInvalidRelativePath(string path)
    {
        var exception = Assert.Throws<ArgumentException>(() => new FeedItem("Post", "Description", DateTimeOffset.UtcNow, path));
        Assert.Equal("RelativePath", exception.ParamName);
    }

    [Theory]
    [InlineData(0x0001, "Title")]
    [InlineData(0xFFFE, "Description")]
    [InlineData(0xD800, "Title")]
    [InlineData(0xDC00, "Description")]
    public void FeedItem_RejectsTextXmlCannotRepresent_NamingTheItem(int invalidCodeUnit, string parameter)
    {
        var text = "Bad" + (char)invalidCodeUnit;
        var title = parameter == "Title" ? text : "Title";
        var description = parameter == "Description" ? text : "Description";
        var exception = Assert.Throws<ArgumentException>(() => new FeedItem(title, description, DateTimeOffset.UtcNow, "blog/post/"));
        Assert.Equal(parameter, exception.ParamName);
        Assert.Contains("'blog/post/'", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WriteAsync_KeepsWhitespaceControlsAndSupplementaryCharacters()
    {
        var text = "Line one\n\tLine two 😀";
        var artifact = new RssFeedArtifact(_ => [new FeedItem(text, text, DateTimeOffset.UnixEpoch, "blog/post/")], "feed.xml");

        var document = XDocument.Parse(await WriteFeedAsync(artifact, CreateContext(pages: ["blog/post/"])));

        var item = Assert.Single(document.Root!.Element("channel")!.Elements("item"));
        Assert.Equal(text, item.Element("title")!.Value);
    }

    [Theory]
    [InlineData("posts/日本語/", "posts/%E6%97%A5%E6%9C%AC%E8%AA%9E/")]
    [InlineData("posts/my%20post/?utm=rss#top", "posts/my post/")]
    [InlineData("Posts/Hello/", "posts/hello/")]
    public async Task WriteAsync_LinksToGeneratedPage_InAnySpelling(string itemPath, string pagePath)
    {
        var artifact = new RssFeedArtifact(_ => [new FeedItem("Post", "Description", DateTimeOffset.UnixEpoch, itemPath)], "feed.xml");

        var document = XDocument.Parse(await WriteFeedAsync(artifact, CreateContext(pages: [pagePath])));

        Assert.Single(document.Root!.Element("channel")!.Elements("item"));
    }

    [Theory]
    [InlineData("posts/helo/")]
    [InlineData("posts/hello")]
    public async Task WriteAsync_RejectsItemWithoutGeneratedPage(string itemPath)
    {
        var artifact = new RssFeedArtifact(_ => [new FeedItem("Post", "Description", DateTimeOffset.UnixEpoch, itemPath)], "feed.xml");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => WriteFeedAsync(artifact, CreateContext(pages: ["", "posts/hello/"])));

        Assert.Contains($"'{itemPath}'", exception.Message, StringComparison.Ordinal);
        Assert.Contains("feed.xml", exception.Message, StringComparison.Ordinal);
    }
}

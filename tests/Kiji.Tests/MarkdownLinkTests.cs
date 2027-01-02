using Kiji.Markdown;
using Kiji.Sitemaps;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Tests;

public sealed class MarkdownLinkTests : IncrementalTestSite
{
    [Theory]
    [InlineData("![Diagram](diagram.svg)", "diagram.svg")]
    [InlineData("![Diagram](missing.svg)", "missing.svg")]
    [InlineData("[Paper](paper.pdf)", "paper.pdf")]
    [InlineData("[Paper](missing.pdf#page=2)", "missing.pdf#page=2")]
    [InlineData("[Paper][1]\n\n[1]: paper.pdf", "paper.pdf")]
    [InlineData("[![Red](images/red.png)](images/red.png)", "images/red.png")]
    [InlineData("[![Red](images/red.png)](missing.pdf)", "missing.pdf")]
    [InlineData("[![Logo](https://example.org/logo.svg)](missing.pdf)", "missing.pdf")]
    [InlineData("![Manual [PDF](/manual.pdf)](missing.svg)", "missing.svg")]
    [InlineData("[Post](stable.md)", "stable.md")]
    [InlineData("[Post](../stable/index.md)", "../stable/index.md")]
    [InlineData("[Styles](../../App.css)", "../../App.css")]
    [InlineData("[Styles](app.css)", "app.css")]
    public async Task RelativeLinkToAFileTheSiteDoesNotPublish_FailsNamingTheMarkdownFileAndTheLink(string body, string url)
    {
        var root = CreateSiteRoot("site");
        await File.WriteAllTextAsync(Path.Combine(root, "content", "diagram.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "paper.pdf"), [1, 2, 3]);
        Directory.CreateDirectory(Path.Combine(root, "content", "images"));
        TestImages.WritePng(Path.Combine(root, "content", "images", "red.png"), 8, 8, SkiaSharp.SKColors.Red);
        await WritePostAsync(root, "changing", "Changing Post", body);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains($"'{url}'", exception.InnerException!.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(root, "content", "changing.md"), exception.InnerException.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("https://example.com/kiji/")]
    public async Task LinksToPublishedFilesAndLinksKijiDoesNotOwn_AreLeftUnchanged(string baseUrl)
    {
        string[] urls =
        [
            "../../app.css", "../../app.css?v=1#top", "../../docs/my%20paper.pdf", "../stable/", "../stable/index.html",
            "../release-1.0", "../release-1.0/", "../../404.html", "../../sitemap.xml", "../missing/", "#top", "?page=1.5",
            "/app.css", "/missing.pdf", "https://example.org/missing.pdf", "//example.org/missing.pdf", "mailto:me@example.org",
            "../../../../outside.pdf",
        ];
        if (baseUrl == "https://example.com/") { urls = urls[..^1]; }
        var root = CreateSiteRoot("site");
        Directory.CreateDirectory(Path.Combine(root, "static", "docs"));
        await File.WriteAllBytesAsync(Path.Combine(root, "static", "docs", "my paper.pdf"), [1, 2, 3]);
        await File.WriteAllTextAsync(Path.Combine(root, "static", "logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        await WritePostAsync(root, "release-1.0", "Release", "Body.");
        await WritePostAsync(root, "changing", "Changing Post",
            "![Logo](../../logo.svg)\n\n" + string.Join("\n\n", urls.Select(static url => $"[Link]({url})")));

        await PublishAsync(root, baseUrl);

        var html = await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "changing", "index.html"));
        Assert.Contains("src=\"../../logo.svg\"", html, StringComparison.Ordinal);
        Assert.All(urls, url => Assert.Contains($"href=\"{url}\"", html, StringComparison.Ordinal));
    }

    [Fact]
    public async Task RemovingALinkedStaticFile_FailsTheNextPublishAndRestoringItReusesThePage()
    {
        var root = CreateSiteRoot("site");
        var paper = Path.Combine(root, "static", "paper.pdf");
        await File.WriteAllBytesAsync(paper, [1, 2, 3]);
        await WritePostAsync(root, "changing", "Changing Post", "[Paper](../../paper.pdf)");
        await BuildAsync(root);

        File.Delete(paper);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));
        Assert.Contains("'../../paper.pdf'", exception.InnerException!.Message, StringComparison.Ordinal);

        await File.WriteAllBytesAsync(paper, [4, 5, 6]);
        var renders = 0;
        await BuildAsync(root, onRender: () => renders++);
        Assert.Equal(0, renders);
        Assert.Equal([4, 5, 6], await File.ReadAllBytesAsync(Path.Combine(root, "dist", "paper.pdf")));
    }

    [Theory]
    [InlineData("![Manual [PDF](ghost.pdf)](https://example.org/logo.svg)")]
    [InlineData("![Manual [PDF](ghost.pdf)][logo]\n\n[logo]: https://example.org/logo.svg")]
    [InlineData("![Manual ![PDF](ghost.png)](https://example.org/logo.svg)")]
    [InlineData("![Manual ![PDF](ghost.svg)](https://example.org/logo.svg)")]
    [InlineData("![Manual *see [PDF](ghost.pdf)*](../../logo.svg)")]
    [InlineData("![Manual [PDF](ghost.pdf)](red.png)")]
    public async Task UrlsInAnImageDescription_AreNotChecked(string body)
    {
        var root = CreateSiteRoot("site");
        await File.WriteAllTextAsync(Path.Combine(root, "static", "logo.svg"), "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        TestImages.WritePng(Path.Combine(root, "content", "red.png"), 8, 8, SkiaSharp.SKColors.Red);
        await WritePostAsync(root, "changing", "Changing Post", body);

        await BuildAsync(root);

        var html = await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "changing", "index.html"));
        Assert.DoesNotContain("=\"ghost", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LinksRewrittenInDocumentProcessed_AreCheckedAfterTheRewrite()
    {
        var root = CreateSiteRoot("site");
        await WritePostAsync(root, "changing", "Changing Post", "[Post](stable.md)");

        await PublishAsync(root, "https://example.com/", static document =>
        {
            foreach (var link in document.Descendants<LinkInline>()) { link.Url = $"../{Path.GetFileNameWithoutExtension(link.Url)}/index.html"; }
        });

        var html = await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "changing", "index.html"));
        Assert.Contains("href=\"../stable/index.html\"", html, StringComparison.Ordinal);
    }

    private static async Task PublishAsync(string root, string baseUrl, Action<MarkdownDocument>? rewrite = null)
    {
        var builder = CreateBuilder(root);
        builder.Services.Configure<MarkdownOptions>(options => options.Pipeline.DocumentProcessed += document => rewrite?.Invoke(document));
        builder.UseSiteInfo(new SiteInfo { BaseUrl = new Uri(baseUrl), Name = "Links" });
        builder.AddSitemap();
        await using var app = builder.BuildSite();
        await app.PublishAsync(Path.Combine(root, "dist"));
    }
}

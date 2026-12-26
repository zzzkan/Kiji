using Markdig;
using Xunit;

namespace Kiji.Markdown.Tests;

public sealed class MarkdownOptionsTests
{
    [Fact]
    public async Task Defaults_RenderUnicodeHeadingIdsAndStrikethrough()
    {
        var html = await TestMarkdownProcessor.Create().ProcessBodyAsync("post.md", "# はじめに\n# はじめに\n\n~~gone~~");
        Assert.Contains("id=\"はじめに\"", html);
        Assert.Contains("id=\"はじめに-1\"", html);
        Assert.Contains("<del>gone</del>", html);
    }

    [Fact]
    public async Task Pipeline_ExtensionsAddedAfterDefaultsStillParseAttributes()
    {
        var processor = TestMarkdownProcessor.Create(static options => options.Pipeline.UseCustomContainers());

        var html = await processor.ProcessBodyAsync("post.md", "::: note {#tip}\nBody\n:::");

        Assert.Contains("id=\"tip\"", html);
    }

    [Fact]
    public async Task ExternalAndSiteRootImages_RenderWithoutPageRenderContext()
    {
        var html = await TestMarkdownProcessor.Create().ProcessBodyAsync(
            "post.md", "![External](https://example.com/a.png)\n\n![Static](/icons/b.png)");

        Assert.Contains("src=\"https://example.com/a.png\"", html);
        Assert.Contains("src=\"/icons/b.png\"", html);
        Assert.DoesNotContain("srcset", html);
    }

    [Fact]
    public async Task ProcessAsync_ParallelRendersOverSharedPipeline_AreIsolated()
    {
        var processor = TestMarkdownProcessor.Create();

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(i => processor.ProcessBodyAsync($"parallel-{i}.md", $"# Title {i}\n\nBody {i}.")));

        for (var i = 0; i < results.Length; i++)
        {
            Assert.Contains($"Title {i}", results[i]);
            Assert.Contains($"Body {i}.", results[i]);
        }
    }
}

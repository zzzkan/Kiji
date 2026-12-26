using Kiji.Markdown;
using Kiji.Paths;
using Kiji.Rendering;
using Xunit;

namespace Kiji.Tests;

public sealed class MarkdownBodyTests
{
    [Fact]
    public async Task RendersBodyAsMarkupWithoutWrapper()
    {
        var content = new MarkdownContent<FrontMatter>("posts", "post.md", Path.Combine(AppContext.BaseDirectory, "post.md"),
            new(new FrontMatter(), string.Empty, "hash", "front-matter-hash"), (_, _) => Task.FromResult("<p>Hello &amp; 日本語</p>"));
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(AppContext.BaseDirectory));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        await using var app = builder.BuildSite();

        var html = await new ComponentRenderer(app.ServiceProvider).RenderComponentAsync<MarkdownBody<FrontMatter>>(
            new Dictionary<string, object?> { [nameof(MarkdownBody<>.Content)] = content });

        Assert.Equal("<p>Hello &amp; 日本語</p>", html);
    }
}

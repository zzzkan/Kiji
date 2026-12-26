using Kiji.Rendering;
using Kiji.Testing;
using Xunit;

namespace Kiji.Markdown.Tests;

public sealed class MarkdownBodyTests
{
    [Fact]
    public async Task RendersBodyAsMarkupWithoutWrapper()
    {
        var content = new MarkdownContent<FrontMatter>("posts", "post.md", Path.Combine(AppContext.BaseDirectory, "post.md"),
            new(new FrontMatter(), string.Empty, "hash", "front-matter-hash"), (_, _) => Task.FromResult("<p>Hello &amp; 日本語</p>"));
        await using var services = ComponentRendering.CreateServices();

        var html = await new ComponentRenderer(services).RenderComponentAsync<MarkdownBody<FrontMatter>>(
            new Dictionary<string, object?> { [nameof(MarkdownBody<>.Content)] = content });

        Assert.Equal("<p>Hello &amp; 日本語</p>", html);
    }
}

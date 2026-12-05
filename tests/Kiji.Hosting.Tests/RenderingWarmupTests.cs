using Xunit;

namespace Kiji.Hosting.Tests;

public sealed class RenderingWarmupTests
{
    [Fact]
    public async Task Sample_RendersAPageThroughKijiRootLayoutAndHead()
    {
        var html = await RenderingWarmup.WarmAsync();

        Assert.StartsWith("<!doctype html><html lang=\"en\"><head>", html, StringComparison.Ordinal);
        Assert.Contains("<title>Title</title>", html, StringComparison.Ordinal);
        Assert.Contains("<meta name=\"description\" content=\"Description\">", html, StringComparison.Ordinal);
        Assert.Contains("<main class=\"layout\"><a href=\"/\">Title</a><p>Body</p></main>", html, StringComparison.Ordinal);
    }
}

using Kiji.Routing;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class StaticPagePlannerTests
{
    [Theory]
    [InlineData("/blog/{slug:alpha}/", "route constraints")]
    [InlineData("/blog/{slug?}/", "optional parameters")]
    [InlineData("/blog/{*slug}/", "catch-all parameters")]
    [InlineData("/blog/archive-{slug}/", "composite segment")]
    [InlineData("/posts/..", "dot segments")]
    [InlineData("/./posts/", "dot segments")]
    [InlineData("/posts/../{slug}/", "dot segments")]
    [InlineData("/posts/%2E%2E", "dot segments")]
    [InlineData("/posts/.%2E/", "dot segments")]
    [InlineData("/posts/%2e./", "dot segments")]
    [InlineData("/posts/%2e/", "dot segments")]
    [InlineData("/posts/..  /", "dot segments")]
    [InlineData("/posts/  ./{slug}/", "dot segments")]
    [InlineData("/posts/%20%2e.%20/", "dot segments")]
    [InlineData("/posts/a%2Fb/", "file name")]
    [InlineData("/posts/a%5Cb/", "file name")]
    [InlineData("/posts/a%00b/", "file name")]
    public void UnsupportedRouteSyntax_FailsWithTemplateAndReason(string template, string reason)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => StaticPageDefinition.Create(template));
        Assert.Contains(template, exception.Message, StringComparison.Ordinal);
        Assert.Contains(reason, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("v1.2", "v1.2")]
    [InlineData("v1%2E2", "v1.2")]
    [InlineData("%252E%252E", "%2E%2E")]
    [InlineData("summer%20sale", "summer sale")]
    public void BindPath_DecodesLiteralSegmentsOnceForTheFileSystem(string segment, string directory)
    {
        var template = $"/posts/{segment}/";

        var (routePath, outputRelativePath) = StaticPageDefinition.Create(template).BindPath(new Dictionary<string, string>());

        Assert.Equal(template, routePath);
        Assert.Equal(Path.Combine("posts", directory, "index.html"), outputRelativePath);
    }
}

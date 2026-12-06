using Xunit;

namespace Kiji.Core.Tests;

public sealed class SiteBasePathTests
{
    [Theory]
    [InlineData("https://example.com/", "/")]
    [InlineData("https://example.com/kiji", "/kiji/")]
    [InlineData("https://example.com/kiji/", "/kiji/")]
    [InlineData("https://example.com/a/b", "/a/b/")]
    public void BaseUrl_AbsolutePathIsTheSiteRootWithTrailingSlash(string baseUrl, string expected)
    {
        Assert.Equal(expected, CreateSite(baseUrl).BaseUrl.AbsolutePath);
    }

    private static SiteInfo CreateSite(string baseUrl)
    {
        return new SiteInfo
        {
            BaseUrl = new Uri(baseUrl),
            Name = "Test Site",
        };
    }
}

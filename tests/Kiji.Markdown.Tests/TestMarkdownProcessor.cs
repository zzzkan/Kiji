using Kiji.Generation;
using Kiji.Paths;
using Kiji.Testing;

namespace Kiji.Markdown.Tests;

internal static class TestMarkdownProcessor
{
    internal static MarkdownProcessor Create(Action<MarkdownOptions>? configure = null)
    {
        var root = Path.GetTempPath();
        var options = new MarkdownOptions();
        configure?.Invoke(options);
        return new MarkdownProcessor(
            new ResolvedSitePaths { OutputDirectory = root, ImageWorkDirectory = Path.Combine(root, "work") },
            new SiteInfo { Name = "Markdown", BaseUrl = new Uri("https://example.test/") },
            new ContentPath([root]), new TrackingImageProcessor(), options);
    }
}

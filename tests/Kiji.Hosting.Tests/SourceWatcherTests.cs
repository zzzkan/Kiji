using Xunit;

namespace Kiji.Hosting.Tests;

public sealed class SourceWatcherTests
{
    [Fact]
    public void DeduplicateChanges_CollapsesRepeatedEventsPerFileKeepingLatestChangeType()
    {
        var contentPath = Path.Combine(Path.GetTempPath(), "site", "content", "2026", "post", "index.md");
        var staticPath = Path.Combine(Path.GetTempPath(), "site", "wwwroot", "site.css");
        List<WatchedChange> events =
        [
            new(WatchedPathSource.Content, WatcherChangeTypes.Created, contentPath, Path.Combine("content", "2026", "post", "index.md")),
            new(WatchedPathSource.Static, WatcherChangeTypes.Changed, contentPath, Path.Combine("content", "2026", "post", "index.md")),
            new(WatchedPathSource.Content, WatcherChangeTypes.Changed, contentPath, Path.Combine("content", "2026", "post", "index.md")),
            new(WatchedPathSource.Static, WatcherChangeTypes.Changed, staticPath, Path.Combine("wwwroot", "site.css")),
        ];

        var deduplicated = SourceWatcher.DeduplicateChanges(events);

        Assert.Equal(2, deduplicated.Count);
        Assert.Equal(WatchedPathSource.Content, deduplicated[0].Source);
        Assert.Equal(WatcherChangeTypes.Changed, deduplicated[0].ChangeType);
        Assert.Equal(contentPath, deduplicated[0].FullPath);
        Assert.Equal(WatchedPathSource.Static, deduplicated[1].Source);
        Assert.Equal(staticPath, deduplicated[1].FullPath);
    }

    [Fact]
    public void GetDisplayPath_UsesWorkingDirectoryStylePathAndKeepsExternalPathAbsolute()
    {
        var displayRoot = Path.Combine(Path.GetTempPath(), "workspace");
        var siteFile = Path.Combine(displayRoot, "docs", "content", "index.md");
        var externalFile = Path.Combine(Path.GetTempPath(), "external", "authors.json");

        Assert.Equal(
            $".{Path.DirectorySeparatorChar}{Path.Combine("docs", "content", "index.md")}",
            SourceWatcher.GetDisplayPath(siteFile, displayRoot));
        Assert.Equal(
            Path.GetFullPath(externalFile),
            SourceWatcher.GetDisplayPath(externalFile, displayRoot));
    }
}

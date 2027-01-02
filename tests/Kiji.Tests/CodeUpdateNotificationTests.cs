using System.Text;
using Kiji.Markdown;
using Kiji.Paths;
using Kiji.Tests.TestSite;
using Xunit;

namespace Kiji.Tests;

[CollectionDefinition(DisableParallelization = true)]
[Collection<CodeUpdateNotificationTests>]
public sealed class CodeUpdateNotificationTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    [Fact]
    public async Task Serve_CodeUpdateNotificationBroadcastsReload()
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_root.FullName), outputPath: null);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        await using var app = builder.BuildSite();
        await using var served = await app.ServeAsync();
        using var socket = await served.ConnectReloadAsync(CancellationToken.None);

        await DevServer.NotifyCodeUpdated();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var buffer = new byte[64];
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        Assert.Equal("reload", Encoding.UTF8.GetString(buffer, 0, result.Count));
    }

    [Fact]
    public async Task Serve_CodeUpdateAppliesFrontMatterDefaultsToUnchangedFiles()
    {
        var content = _root.CreateSubdirectory("content").FullName;
        await File.WriteAllTextAsync(Path.Combine(content, "hello-world.md"), "No front matter");
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_root.FullName), outputPath: null);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        builder.AddMarkdownContent<EditedFrontMatter, Post>(
            static source => new Post(Path.GetFileNameWithoutExtension(source.Id), source.FrontMatter.Title, "desc", default),
            options => options.Directory = content);
        TestArticleContents.MapSite(builder);
        EditedFrontMatter.DefaultTitle = "Before the edit";
        await using var app = builder.BuildSite();
        await using var served = await app.ServeAsync();
        Assert.Contains("<h1>Before the edit</h1>", await served.Client.GetStringAsync("/blog/hello-world/"), StringComparison.Ordinal);

        EditedFrontMatter.DefaultTitle = "After the edit";
        await DevServer.NotifyCodeUpdated();

        Assert.Contains("<h1>After the edit</h1>", await served.Client.GetStringAsync("/blog/hello-world/"), StringComparison.Ordinal);
    }

    private sealed class EditedFrontMatter
    {
        internal static string DefaultTitle { get; set; } = string.Empty;

        public string Title { get; init; } = DefaultTitle;
    }

    public void Dispose() => _root.Delete(recursive: true);
}

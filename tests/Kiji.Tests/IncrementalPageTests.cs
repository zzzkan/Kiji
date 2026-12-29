using Kiji.Markdown;
using Kiji.Paths;
using Kiji.Tests.TestSite;
using Kiji.Tests.TestSite.ErrorHandling;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Tests;

public sealed class IncrementalPageTests : IncrementalTestSite
{
    [Theory]
    [InlineData("Changed", "Original body.")]
    [InlineData("Changing Post", "Edited body.")]
    public async Task CollectionItemParameters_ReuseAndTrackTheItemWithoutReadingItsSource(string title, string body)
    {
        var root = CreateSiteRoot("item-parameters");
        var log = new ContentRenderLog();
        await using var site = CreateArticleBuilder(root, log).BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        Assert.Equal(1, log.Counts["stable"]);
        Assert.Equal(1, log.Counts["changing"]);
        await WritePostAsync(root, "changing", title, body);
        await site.PublishAsync("dist");
        Assert.Equal(1, log.Counts["stable"]);
        Assert.Equal(2, log.Counts["changing"]);

        var scratch = CreateSiteRoot("item-parameters-full");
        await WritePostAsync(scratch, "changing", title, body);
        await using var clean = CreateArticleBuilder(scratch, new ContentRenderLog()).BuildSite();
        await clean.PublishAsync("dist");
        DirectorySnapshot.Read(Path.Combine(scratch, "dist")).AssertMatches(Path.Combine(root, "dist"));
    }

    [Fact]
    public async Task CollectionItemNavigation_ChangingNeighborsRerendersThePage()
    {
        var root = CreateSiteRoot("item-navigation");
        await WritePostAsync(root, "third", "Third", "Third body.");
        var log = new ContentRenderLog();
        await using var site = CreateArticleBuilder(root, log, navigation: true).BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        Assert.Equal(1, log.Counts["stable"]);
        await WritePostAsync(root, "third", "A Third", "Third body.");
        await site.PublishAsync("dist");
        Assert.Equal(2, log.Counts["stable"]);
        var output = Path.Combine(root, "dist", "articles", "stable", "index.html");
        Assert.Contains("previous:changing|next:|", await File.ReadAllTextAsync(output), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ItemParameterIdentity_DistinguishesServiceKeysWithTheSameDirectoryAndId()
    {
        var root = CreateSiteRoot("keyed-parameters");
        var log = new ContentRenderLog();
        var builder = TestSiteFactory.CreateSite(root, Path.Combine(root, "static"));
        builder.Services.AddSingleton(log);
        builder.AddKeyedMarkdownContent<FrontMatter, ContentArticle>("first",
            content => ContentArticle.Create(content) with { Title = "First source" });
        builder.AddKeyedMarkdownContent<FrontMatter, ContentArticle>("second",
            content => ContentArticle.Create(content) with { Title = "Second source" });
        var key = "first";
        builder.AddPageParameters<ContentArticlePage>(services =>
        [new
        {
            Slug = "selected",
            Article = services.GetRequiredKeyedService<ContentCollection<ContentArticle>>(key)["stable.md"],
        }]);
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        Assert.Equal(1, log.Counts["selected"]);
        key = "second";
        await site.PublishAsync("dist");
        Assert.Equal(2, log.Counts["selected"]);
        Assert.Contains("Second source", await File.ReadAllTextAsync(Path.Combine(root, "dist", "articles", "selected", "index.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CachedFrontMatterItems_StayIdentifiedAcrossSnapshots()
    {
        var root = CreateSiteRoot("front-matter-items");
        var log = new ContentRenderLog();
        await using var site = CreateItemBuilder(root, log, static content => content.FrontMatter).BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        Assert.Equal(1, log.Counts["stable"]);
        Assert.Equal(1, log.Counts["changing"]);
        await WritePostAsync(root, "changing", "Changed Post", "Original body.");
        await site.PublishAsync("dist");
        Assert.Equal(1, log.Counts["stable"]);
        Assert.Equal(2, log.Counts["changing"]);
        Assert.Contains("Changed Post", await File.ReadAllTextAsync(
            Path.Combine(root, "dist", "content-items", "changing", "index.html")), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstancesSharedByItems_LoadAndAreNotIdentifiedAsOneItem(bool strings)
    {
        var root = CreateSiteRoot("shared-items");
        var log = new ContentRenderLog();
        var shared = new FrontMatter { Title = "Shared" };
        var builder = strings
            ? CreateItemBuilder(root, log, static _ => "")
            : CreateItemBuilder(root, log, _ => shared);
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        var renders = strings ? 1 : 2;
        Assert.Equal(renders, log.Counts["stable"]);
        Assert.Equal(renders, log.Counts["changing"]);
    }

    private static HostApplicationBuilder CreateItemBuilder<TModel>(string root, ContentRenderLog log,
        Func<MarkdownContent<FrontMatter>, TModel> select)
        where TModel : class
    {
        var builder = TestSiteFactory.CreateSite(root, Path.Combine(root, "static"));
        builder.Services.AddSingleton(log);
        builder.AddMarkdownContent(select);
        builder.AddPageParameters<ContentItemPage>(services =>
        {
            var items = services.GetRequiredService<ContentCollection<TModel>>();
            return [new { Slug = "stable", Item = items["stable.md"] }, new { Slug = "changing", Item = items["changing.md"] }];
        });
        return builder;
    }

    [Fact]
    public async Task RetainedSharedItem_FailsTheNextPublish()
    {
        var root = CreateSiteRoot("stale-shared-item");
        var builder = TestSiteFactory.CreateSite(root, Path.Combine(root, "static"));
        builder.Services.AddSingleton(new ContentRenderLog());
        var shared = new FrontMatter { Title = "Shared" };
        builder.AddMarkdownContent<FrontMatter, FrontMatter>(_ => shared);
        FrontMatter? retained = null;
        builder.AddPageParameters<ContentItemPage>(services =>
        {
            retained ??= services.GetRequiredService<ContentCollection<FrontMatter>>().First();
            return [new { Slug = "shared", Item = retained }];
        });
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");

        var error = await Assert.ThrowsAnyAsync<Exception>(() => site.PublishAsync("dist"));
        Assert.Contains("previous content snapshot", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CopiedModelsAndItemArrays_RenderOnEveryBuild(bool array)
    {
        var root = CreateSiteRoot("unregistered-parameters");
        var log = new ContentRenderLog();
        var builder = CreateArticleBuilder(root, log, mapPages: false);
        builder.AddPageParameters<ContentArticlePage>(services => services.GetRequiredService<ContentCollection<ContentArticle>>()
            .Select(article => new
            {
                article.Slug,
                Article = array ? article : article with { },
                Items = array ? new[] { article } : null,
            }));
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        Assert.Equal(2, log.Counts["stable"]);
        Assert.Equal(2, log.Counts["changing"]);
    }

    [Fact]
    public async Task PreviousSnapshotItem_FailsTrackedRenderingAndPlanning_ButCanRenderInDevelopment()
    {
        var root = CreateSiteRoot("stale-parameters");
        var builder = CreateArticleBuilder(root, new ContentRenderLog(), mapPages: false);
        ContentArticle? retained = null;
        builder.AddPageParameters<ContentArticlePage>(services =>
        {
            retained ??= services.GetRequiredService<ContentCollection<ContentArticle>>()["stable.md"];
            return [new { retained.Slug, Article = retained }];
        });
        await using var site = builder.BuildSite();
        await using (var development = CreateArticleBuilder(root, new ContentRenderLog()).BuildSite())
        {
            var developmentPage = development.CreateSnapshot().Pages[0];
            development.InvalidateContent();
            Assert.Contains("Post", await development.RenderPageAsync(developmentPage, CancellationToken.None), StringComparison.Ordinal);
        }
        await site.PublishAsync("dist");
        File.Delete(Path.Combine(root, ".kiji", "cache", "manifest.json"));
        var renderError = await Assert.ThrowsAnyAsync<Exception>(() => site.PublishAsync("dist"));
        Assert.Contains("previous content snapshot", renderError.ToString(), StringComparison.Ordinal);

        retained = null;
        await site.PublishAsync("dist");
        var planningError = await Assert.ThrowsAnyAsync<Exception>(() => site.PublishAsync("dist"));
        Assert.Contains("previous content snapshot", planningError.ToString(), StringComparison.Ordinal);
    }

    private static HostApplicationBuilder CreateArticleBuilder(string root, ContentRenderLog log,
        bool navigation = false, bool mapPages = true, bool renderBodies = false,
        bool showNavigation = false, bool projectionRendersBody = false)
    {
        var builder = TestSiteFactory.CreateSite(root, Path.Combine(root, "static"));
        builder.Services.AddSingleton(log);
        builder.AddMarkdownContent<FrontMatter, ContentArticle>(content =>
        {
            var article = ContentArticle.Create(content);
            return projectionRendersBody
                ? article with { Excerpt = content.RenderAsync().AsTask().GetAwaiter().GetResult() }
                : article;
        });
        if (mapPages)
        {
            builder.AddPageParameters<ContentArticlePage>(services =>
            {
                var articles = services.GetRequiredService<ContentCollection<ContentArticle>>()
                    .OrderBy(article => article.Title, StringComparer.Ordinal).ToArray();
                return articles.Select((article, index) => new
                {
                    article.Slug,
                    Article = article,
                    RenderBody = renderBodies,
                    ShowNavigation = showNavigation,
                    Previous = navigation && index > 0 ? articles[index - 1] : null,
                    Next = navigation && index + 1 < articles.Length ? articles[index + 1] : null,
                });
            });
        }
        return builder;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarkdownDigests_TrackMetadataSeparatelyFromTheBody(bool editFrontMatter)
    {
        var root = CreateSiteRoot("split-digests");
        var log = new ContentRenderLog();
        static HostApplicationBuilder Create(string directory, ContentRenderLog observer)
        {
            var builder = CreateArticleBuilder(directory, observer, renderBodies: true, showNavigation: true);
            builder.AddPageParameters<ContentArticleListPage>(_ =>
                [new { Kind = "metadata" }, new { Kind = "front-matter" }, new { Kind = "count" }]);
            return builder;
        }
        await using var site = Create(root, log).BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        Assert.All(log.Counts.Values, count => Assert.Equal(1, count));
        var title = editFrontMatter ? "Changed Post" : "Changing Post";
        await WritePostAsync(root, "changing", title, "Edited body.");
        await site.PublishAsync("dist");
        Assert.Equal(2, log.Counts["changing"]);
        Assert.Equal(editFrontMatter ? 2 : 1, log.Counts["stable"]);
        foreach (var kind in new[] { "metadata", "front-matter", "count" })
        {
            Assert.Equal(editFrontMatter ? 2 : 1, log.Counts["list-" + kind]);
        }

        var scratch = CreateSiteRoot("split-digests-full");
        await WritePostAsync(scratch, "changing", title, "Edited body.");
        await using var clean = Create(scratch, new ContentRenderLog()).BuildSite();
        await clean.PublishAsync("dist");
        DirectorySnapshot.Read(Path.Combine(scratch, "dist")).AssertMatches(Path.Combine(root, "dist"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarkdownBodyRead_ByProjectionOrList_InvalidatesTheListing(bool projection)
    {
        var root = CreateSiteRoot("body-listing");
        var log = new ContentRenderLog();
        HostApplicationBuilder Create(string directory, ContentRenderLog observer)
        {
            var builder = CreateArticleBuilder(directory, observer, projectionRendersBody: projection);
            builder.AddPageParameters<ContentArticleListPage>(_ => [new { Kind = projection ? "metadata" : "render" }]);
            return builder;
        }
        await using var site = Create(root, log).BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        var listing = "list-" + (projection ? "metadata" : "render");
        Assert.Equal(1, log.Counts[listing]);
        await WritePostAsync(root, "changing", "Changing Post", "Edited body.");
        await site.PublishAsync("dist");
        Assert.Equal(2, log.Counts[listing]);
        var output = Path.Combine(root, "dist", "article-list", projection ? "metadata" : "render", "index.html");
        Assert.Contains("Edited body.", await File.ReadAllTextAsync(output), StringComparison.Ordinal);

        var scratch = CreateSiteRoot("body-listing-full");
        await WritePostAsync(scratch, "changing", "Changing Post", "Edited body.");
        await using var clean = Create(scratch, new ContentRenderLog()).BuildSite();
        await clean.PublishAsync("dist");
        DirectorySnapshot.Read(Path.Combine(scratch, "dist")).AssertMatches(Path.Combine(root, "dist"));
    }

    [Fact]
    public async Task ProjectionRenderingABodyWithLocalImages_FailsInsteadOfBlockingThePublish()
    {
        var root = CreateSiteRoot("projection-images");
        await WritePostAsync(root, "stable", "Stable Post", "![Photo](photo.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "photo.png"), [1, 2, 3]);
        var builder = CreateArticleBuilder(root, new ContentRenderLog(), mapPages: false, projectionRendersBody: true);
        builder.AddPageParameters<ContentArticleListPage>(_ => [new { Kind = "metadata" }, new { Kind = "front-matter" }]);
        await using var site = builder.BuildSite();
        var error = await Assert.ThrowsAnyAsync<Exception>(() => site.PublishAsync("dist").WaitAsync(TimeSpan.FromSeconds(60)));
        Assert.Contains("within a page render", error.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlwaysRender_ChildOrLayout_RefreshesUntrackedState(bool useLayout)
    {
        var output = Path.Combine(_testDir, "dist");
        foreach (var value in new[] { "first", "second" })
        {
            var builder = TestSiteFactory.CreateSite(_testDir, Path.Combine(_testDir, "static"));
            builder.Services.AddSingleton<Func<string>>(() => value);
            builder.AddPageParameters<RenderPolicyPage>(_ => [new { Kind = "cached" }, new { Kind = "child" }]);
            if (useLayout) { builder.UseDefaultLayout<AlwaysRenderLayout>(); }
            await using var app = builder.BuildSite();
            await app.PublishAsync(output);
        }

        Assert.Contains("second", await File.ReadAllTextAsync(Path.Combine(output, "policy/child/index.html")), StringComparison.Ordinal);
        Assert.Contains(useLayout ? "second" : "first", await File.ReadAllTextAsync(Path.Combine(output, "policy/cached/index.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthyErrorBoundary_PreventsPageReuse()
    {
        var renders = 0;
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_testDir), typeof(BoundaryPolicyPage));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        builder.Services.AddSingleton<Action>(() => renders++);
        await using var app = builder.BuildSite();

        await app.PublishAsync(Path.Combine(_testDir, "dist"));
        await app.PublishAsync(Path.Combine(_testDir, "dist"));

        Assert.Equal(2, renders);
        Assert.Contains("Healthy child", await File.ReadAllTextAsync(Path.Combine(_testDir, "dist", "boundary-policy", "index.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PageInfo_BaseUrlChangeInvalidatesCachedCanonicalUrls()
    {
        var root = CreateSiteRoot("page-info");
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, RecordRender);
        var initialRenders = renders;

        await BuildWithBasePath(root);
        Assert.True(renders > initialRenders);
        var homePath = Path.Combine(root, "dist", "index.html");
        Assert.Contains("href=\"https://example.com/kiji/\"", await File.ReadAllTextAsync(homePath), StringComparison.Ordinal);
        Assert.Contains("href=\"https://example.com/kiji/404.html\"",
            await File.ReadAllTextAsync(Path.Combine(root, "dist", "404.html")), StringComparison.Ordinal);

        var changedRenders = renders;
        await BuildWithBasePath(root);
        Assert.Equal(changedRenders, renders);

        var scratch = CreateSiteRoot("page-info-scratch");
        await BuildWithBasePath(scratch);
        DirectorySnapshot.Read(Path.Combine(scratch, "dist")).AssertMatches(Path.Combine(root, "dist"));

        async Task BuildWithBasePath(string siteRoot)
        {
            var builder = CreateBuilder(siteRoot, RecordRender);
            builder.UseSiteInfo(TestArticleContents.CreateSiteInfoWithBasePath());
            await using var app = builder.BuildSite();
            await app.PublishAsync(Path.Combine(siteRoot, "dist"));
        }
    }

    [Fact]
    public async Task IncrementalBuild_DependencyOfUnknownKindRendersItsPage()
    {
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        var root = CreateSiteRoot("unknown-kind");
        await BuildAsync(root, RecordRender);
        renders = 0;
        await BuildAsync(root, RecordRender);
        var unchanged = renders;

        var manifestPath = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(manifestPath, TestContext.Current.CancellationToken))!;
        foreach (var page in json["Pages"]!.AsArray().Where(page => page!["Dependencies"]!.AsArray().Count > 0))
        {
            page!["Dependencies"]![0]!["Kind"] = "from-a-newer-kiji";
        }
        await File.WriteAllTextAsync(manifestPath, json.ToJsonString(), TestContext.Current.CancellationToken);
        renders = 0;
        await BuildAsync(root, RecordRender);

        Assert.True(renders > unchanged, $"{renders} renders after the change, {unchanged} without it.");
    }

    [Fact]
    public async Task IdLookup_BodyEdit_RerendersOnlyThePageThatLooksTheItemUp()
    {
        var root = CreateSiteRoot("id-lookup");
        var log = new ContentRenderLog();
        var builder = CreateBuilder(root);
        builder.Services.AddSingleton(log);
        builder.AddPageParameters<ItemLookupTestPage>(TestArticleContents.MarkdownPages);
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");

        await WritePostAsync(root, "changing", "Changing Post", "Edited body.");
        await site.PublishAsync("dist");

        Assert.Equal(2, log.Counts["lookup-changing"]);
        Assert.Equal(1, log.Counts["lookup-stable"]);
    }

    [Fact]
    public async Task SecondBuild_NoChanges_SkipsPagesAndKeepsOutputsIdentical()
    {
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        var root = CreateSiteRoot("site");
        await BuildAsync(root, RecordRender);

        var distDir = Path.Combine(root, "dist");
        var before = DirectorySnapshot.Read(distDir);
        var initialRenders = renders;
        Assert.True(initialRenders > 0);
        var stray = Path.Combine(distDir, "manually-added.txt");
        await File.WriteAllTextAsync(stray, "not produced");
        var strayTree = Path.Combine(distDir, "manually-added");
        for (var i = 0; i < 32; i++)
        {
            var directory = Path.Combine(strayTree, i.ToString(System.Globalization.CultureInfo.InvariantCulture), "nested");
            Directory.CreateDirectory(directory);
            await File.WriteAllTextAsync(Path.Combine(directory, "stray.txt"), "not produced");
        }

        await BuildAsync(root, RecordRender);

        Assert.Equal(initialRenders, renders);
        Assert.False(File.Exists(stray));
        Assert.False(Directory.Exists(strayTree));
        before.AssertMatches(distDir);
        foreach (var (path, entry) in before.Files.Where(static file => file.Key.EndsWith("index.html", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.Equal(entry.LastWriteTimeUtc, File.GetLastWriteTimeUtc(Path.Combine(distDir, path)));
        }
    }

    [Fact]
    public async Task IncrementalBuild_ChangedPost_MatchesFromScratchBuild()
    {
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        var incrementalRoot = CreateSiteRoot("incremental");
        await BuildAsync(incrementalRoot, RecordRender);
        var initialRenders = renders;

        await WritePostAsync(incrementalRoot, "changing", "Changing Reloaded", "Updated body text.");
        await BuildAsync(incrementalRoot, RecordRender);

        var changedHtml = await File.ReadAllTextAsync(Path.Combine(incrementalRoot, "dist", "md", "changing", "index.html"));
        Assert.Contains("Updated body text.", changedHtml, StringComparison.Ordinal);
        Assert.Equal(initialRenders + 1, renders);

        var scratchRoot = CreateSiteRoot("scratch");
        await WritePostAsync(scratchRoot, "changing", "Changing Reloaded", "Updated body text.");
        await BuildAsync(scratchRoot);

        DirectorySnapshot.Read(Path.Combine(scratchRoot, "dist")).AssertMatches(Path.Combine(incrementalRoot, "dist"));
    }

    [Theory]
    [InlineData("notes")]
    [InlineData("content")]
    public async Task IncrementalBuild_EditInOneContentDirectory_SkipsPagesReadingAnother(string notesDirectory)
    {
        var root = Path.Combine(_testDir, "scoped");
        Directory.CreateDirectory(Path.Combine(root, "content", "posts"));
        Directory.CreateDirectory(Path.Combine(root, "content", notesDirectory));
        Directory.CreateDirectory(Path.Combine(root, "static"));

        await WritePostAsync(root, Path.Combine("posts", "first"), "First Post", "Post body.");
        await WritePostAsync(root, Path.Combine(notesDirectory, "alpha"), "Alpha Note", "Note body.");

        var log = new ContentRenderLog();
        await BuildScopedAsync(root, notesDirectory, log);

        var notesIndex = Path.Combine(root, "dist", "notes", "all", "index.html");
        var postPage = Path.Combine(root, "dist", "md", "first", "index.html");

        await WritePostAsync(root, Path.Combine("posts", "first"), "First Post", "Edited post body.");
        await BuildScopedAsync(root, notesDirectory, log);

        Assert.Contains("Edited post body.", await File.ReadAllTextAsync(postPage), StringComparison.Ordinal);
        Assert.Equal(1, log.Counts["notes"]);

        await WritePostAsync(root, Path.Combine(notesDirectory, "beta"), "Beta Note", "Second note.");
        await BuildScopedAsync(root, notesDirectory, log);

        Assert.Equal(2, log.Counts["notes"]);
        Assert.Contains("beta: Beta Note", await File.ReadAllTextAsync(notesIndex), StringComparison.Ordinal);
    }

    [Fact]
    public async Task IncrementalBuild_PageEnumeratingTheDictionary_ReRendersWhenAnotherPostChanges()
    {
        var root = CreateSiteRoot("related");
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        await BuildRelatedAsync(root, RecordRender);
        var initialRenders = renders;

        var relatedPage = Path.Combine(root, "dist", "related", "stable", "index.html");
        var relatedStampBefore = File.GetLastWriteTimeUtc(relatedPage);

        await WritePostAsync(root, "changing", "Changing Renamed", "Body.");
        await BuildRelatedAsync(root, RecordRender);

        Assert.Contains("Changing Renamed", await File.ReadAllTextAsync(relatedPage), StringComparison.Ordinal);
        Assert.NotEqual(relatedStampBefore, File.GetLastWriteTimeUtc(relatedPage));

        Assert.Equal(initialRenders + 1, renders);
    }

    private static async Task BuildRelatedAsync(string root, Action onRender)
    {
        var builder = CreateBuilder(root, onRender);
        builder.AddPageParameters<RelatedPostsTestPage>(TestArticleContents.MarkdownPages);
        await using var app = builder.BuildSite();
        await app.PublishAsync("dist");
    }

    private static async Task BuildScopedAsync(string root, string notesDirectory, ContentRenderLog log)
    {
        var builder = CreateBuilder(root, directory: "content/posts");
        builder.Services.AddSingleton(log);
        builder.AddMarkdownContent<FrontMatter, ScopedNote>(ScopedNote.Create,
            options => options.Directory = Path.Combine("content", notesDirectory));
        builder.AddPageParameters<ScopedNotesIndexPage>(static _ => [new { Kind = "all" }]);
        await using var app = builder.BuildSite();
        await app.PublishAsync("dist");
    }

    [Fact]
    public async Task SameLengthAndTimestamp_ContentChangeIsDetected()
    {
        var root = CreateSiteRoot("stamp");
        await using var app = CreateBuilder(root).BuildSite();
        await app.PublishAsync("dist");
        var path = Path.Combine(root, "content", "stable.md");
        var stamp = File.GetLastWriteTimeUtc(path);
        var original = await File.ReadAllTextAsync(path);
        await File.WriteAllTextAsync(path, original.Replace("Stable body.", "Edited body.", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(path, stamp);
        await app.PublishAsync("dist");
        Assert.Contains("Edited body.", await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "stable", "index.html")), StringComparison.Ordinal);
    }
}

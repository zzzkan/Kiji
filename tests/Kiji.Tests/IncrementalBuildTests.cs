using Kiji.Images;
using Kiji.Images.Skia;
using Kiji.Incremental;
using Kiji.Markdown;
using Kiji.Paths;
using Kiji.Sitemaps;
using Kiji.StaticAssets;
using Kiji.Tests.TestSite;
using Kiji.Tests.TestSite.ErrorHandling;
using Kiji.Tests.TestSite.Pages;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Tests;

public sealed class IncrementalBuildTests : IDisposable
{
    private readonly string _testDir;

    public IncrementalBuildTests()
    {
        _testDir = Path.Combine(Path.GetTempPath(), $"IncrementalBuildTests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            Directory.Delete(_testDir, recursive: true);
        }
    }

    [Fact]
    public async Task CollectionItemParameters_ReuseAndTrackTheItemWithoutReadingItsSource()
    {
        var root = CreateSiteRoot("item-parameters");
        var log = new ContentRenderLog();
        await using var site = CreateArticleBuilder(root, log).BuildSite();
        await site.PublishAsync("dist");
        await site.PublishAsync("dist");
        Assert.Equal(1, log.Counts["stable"]);
        Assert.Equal(1, log.Counts["changing"]);
        await WritePostAsync(root, "changing", "Changed", "New body.");
        await site.PublishAsync("dist");
        Assert.Equal(1, log.Counts["stable"]);
        Assert.Equal(2, log.Counts["changing"]);

        var scratch = CreateSiteRoot("item-parameters-full");
        await WritePostAsync(scratch, "changing", "Changed", "New body.");
        await using var clean = CreateArticleBuilder(scratch, new ContentRenderLog()).BuildSite();
        await clean.PublishAsync("dist");
        AssertDirectoriesIdentical(Path.Combine(scratch, "dist"), Path.Combine(root, "dist"));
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
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(root, "static"));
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
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(root, "static"));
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
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(root, "static"));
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
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(root, "static"));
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
        AssertDirectoriesIdentical(Path.Combine(scratch, "dist"), Path.Combine(root, "dist"));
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
        AssertDirectoriesIdentical(Path.Combine(scratch, "dist"), Path.Combine(root, "dist"));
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

    [Fact]
    public async Task MappedStaticAssets_AreRetainedRepairedAndRetiredByPublicPath()
    {
        var source = Path.Combine(_testDir, "library.css");
        await File.WriteAllTextAsync(source, "blue");
        var sourceStamp = File.GetLastWriteTimeUtc(source);
        var catalogPath = Path.Combine(_testDir, "assets.json");
        void WriteCatalog(string target)
        {
            TestSiteAssets.WriteManifest(catalogPath, [new StaticAsset(source, target)], []);
        }
        WriteCatalog("_content/library/first.css");
        var options = new ResolvedSitePaths
        {
            OutputDirectory = Path.Combine(_testDir, "dist"),
            ImageWorkDirectory = Path.Combine(_testDir, "work"),
            AssetManifestPath = catalogPath,
        };
        async Task Sync()
        {
            var output = Generation.OutputTree.Open(options, previous: null, new Dictionary<string, string>(),
                Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
            var files = await output.SyncStaticFilesAsync(StaticAssetManifest.Load(catalogPath, null, TestArticleContents.CreateSiteInfo().BaseUrl).Assets);
            output.Reconcile(new BuildManifest { StaticFiles = files });
        }
        await Sync();
        var first = Path.Combine(options.OutputDirectory, "_content", "library", "first.css");
        Assert.Equal("blue", await File.ReadAllTextAsync(first));

        await File.WriteAllTextAsync(source, "cyan");
        File.SetLastWriteTimeUtc(source, sourceStamp);
        await Sync();
        Assert.Equal("cyan", await File.ReadAllTextAsync(first));

        await File.WriteAllTextAsync(first, "bad!");
        await Sync();
        Assert.Equal("cyan", await File.ReadAllTextAsync(first));
        WriteCatalog("_content/library/second.css");
        await Sync();
        Assert.False(File.Exists(first));
        Assert.Equal("cyan", await File.ReadAllTextAsync(Path.Combine(options.OutputDirectory, "_content", "library", "second.css")));

        File.Delete(source);
        await Assert.ThrowsAsync<FileNotFoundException>(Sync);
    }

    [Fact]
    public async Task ReusingAppForSameOutput_ReloadsContentAndMatchesFreshBuild()
    {
        var root = CreateSiteRoot("reused");
        await using var app = CreateBuilder(root).BuildSite();
        await app.PublishAsync(Path.Combine(root, "dist"));
        await WritePostAsync(root, "changing", "Changed", "Freshly loaded content.");
        await app.PublishAsync(Path.Combine(root, "dist"));

        var scratch = CreateSiteRoot("scratch");
        await WritePostAsync(scratch, "changing", "Changed", "Freshly loaded content.");
        await BuildAsync(scratch);
        AssertDirectoriesIdentical(Path.Combine(scratch, "dist"), Path.Combine(root, "dist"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AlwaysRender_ChildOrLayout_RefreshesUntrackedState(bool useLayout)
    {
        var output = Path.Combine(_testDir, "dist");
        foreach (var value in new[] { "first", "second" })
        {
            var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_testDir, Path.Combine(_testDir, "obj", "site")));
            builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
            TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(_testDir, "static"));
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
        AssertDirectoriesIdentical(Path.Combine(scratch, "dist"), Path.Combine(root, "dist"));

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
    public async Task IncrementalBuild_MalformedManifestFallsBackToFullBuild()
    {
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        var root = CreateSiteRoot("malformed");
        await BuildAsync(root, RecordRender);
        var manifestPath = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var original = await File.ReadAllTextAsync(manifestPath);
        var expected = SnapshotDirectory(Path.Combine(root, "dist"));

        foreach (var damage in new[] { "old-schema", "old-code-identity", "invalid-json", "null-pages", "null-page", "duplicate-page", "missing-dependencies", "empty-parameter-hash", "outside-output", "null-bundle", "outside-bundle" })
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(original)!;
            var pages = json["Pages"]!.AsArray();
            switch (damage)
            {
                case "old-schema": json["SchemaVersion"] = 2; break;
                case "old-code-identity":
                    json["CodeDependencies"] = new System.Text.Json.Nodes.JsonArray("Kiji:" + new string('a', 64));
                    break;
                case "null-bundle": json["HtmlFile"] = null; break;
                case "outside-bundle": json["HtmlFile"] = "html-../outside.bin"; break;
                case "empty-parameter-hash": pages[0]!["ParametersHash"] = ""; break;
                case "null-pages": json["Pages"] = null; break;
                case "null-page": pages[0] = null; break;
                case "duplicate-page": pages.Add(pages[0]!.DeepClone()); break;
                case "missing-dependencies": pages[0]!["Dependencies"] = null; break;
                case "outside-output": pages[0]!["AdditionalOutputs"] = new System.Text.Json.Nodes.JsonArray("../outside"); break;
            }
            var previousRenders = renders;
            await File.WriteAllTextAsync(manifestPath, damage == "invalid-json" ? "{" : json.ToJsonString());
            await BuildAsync(root, RecordRender);
            Assert.True(renders > previousRenders, damage);
            var rebuilt = System.Text.Json.Nodes.JsonNode.Parse(await File.ReadAllTextAsync(manifestPath))!;
            Assert.Equal(BuildManifest.CurrentSchemaVersion, rebuilt["SchemaVersion"]!.GetValue<int>());
            var actual = SnapshotDirectory(Path.Combine(root, "dist"));
            Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), actual.Keys.Order(StringComparer.Ordinal));
            foreach (var (path, entry) in expected)
            {
                Assert.Equal(entry.Bytes, actual[path].Bytes);
            }
        }
    }

    [Fact]
    public async Task ItemParameter_BodyEdit_RerendersOnlyThePageReceivingTheItem()
    {
        var root = CreateSiteRoot("item-parameter-body");
        var log = new ContentRenderLog();
        await using var site = CreateArticleBuilder(root, log).BuildSite();
        await site.PublishAsync("dist");

        await WritePostAsync(root, "changing", "Changing Post", "Edited body.");
        await site.PublishAsync("dist");

        Assert.Equal(2, log.Counts["changing"]);
        Assert.Equal(1, log.Counts["stable"]);
    }

    [Fact]
    public async Task IdLookup_BodyEdit_RerendersOnlyThePageThatLooksTheItemUp()
    {
        var root = CreateSiteRoot("id-lookup");
        var log = new ContentRenderLog();
        var builder = CreateBuilder(root);
        builder.Services.AddSingleton(log);
        builder.AddPageParameters<ItemLookupTestPage>(static services => services
            .GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>()
            .Select(static post => new { Slug = Path.GetFileNameWithoutExtension(post.Id), ContentKey = post.Id }));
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
        var before = SnapshotDirectory(distDir);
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
        var after = SnapshotDirectory(distDir);
        Assert.Equal(before.Keys.Order(StringComparer.OrdinalIgnoreCase), after.Keys.Order(StringComparer.OrdinalIgnoreCase));
        foreach (var (path, (bytes, lastWrite)) in before)
        {
            Assert.Equal(bytes, after[path].Bytes);

            if (path.EndsWith("index.html", StringComparison.OrdinalIgnoreCase))
            {
                Assert.Equal(lastWrite, after[path].LastWriteTimeUtc);
            }
        }
    }

    [Fact]
    public async Task FirstPublish_RefusesAnExistingDirectoryBeforeWritingOrRemovingFiles()
    {
        var root = CreateSiteRoot("existing-output");
        var output = Directory.CreateDirectory(Path.Combine(root, "dist"));
        var source = Path.Combine(output.FullName, "About.razor");
        await File.WriteAllTextAsync(source, "@page \"/about\"");
        var original = await File.ReadAllBytesAsync(source);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains("empty output directory", error.Message, StringComparison.Ordinal);
        Assert.Equal(original, await File.ReadAllBytesAsync(source));
        Assert.False(File.Exists(Path.Combine(output.FullName, "index.html")));
    }

    [Fact]
    public async Task LegacyOutput_RequiresMatchingFilesBeforeTakingOwnership()
    {
        var root = CreateSiteRoot("legacy-output");
        await BuildAsync(root);
        var output = Path.Combine(root, "dist");
        var marker = Path.Combine(output, ".kiji-output");
        Directory.Delete(marker);
        var page = Path.Combine(output, "md", "stable", "index.html");
        var original = await File.ReadAllBytesAsync(page);
        await File.WriteAllTextAsync(page, "edited");

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));
        Assert.Equal("edited", await File.ReadAllTextAsync(page));

        await File.WriteAllBytesAsync(page, original);
        var extra = Path.Combine(output, "About.razor");
        await File.WriteAllTextAsync(extra, "source");
        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));
        Assert.Equal("source", await File.ReadAllTextAsync(extra));

        File.Delete(extra);
        await BuildAsync(root);
        Assert.True(Directory.Exists(marker));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutputDirectoryContainingGit_IsRefusedBeforeAnythingIsRemoved(bool directory)
    {
        var root = CreateSiteRoot("git-output");
        var distDir = Path.Combine(root, "dist");
        var git = Path.Combine(distDir, ".git");
        var existing = Path.Combine(distDir, "existing.txt");
        Directory.CreateDirectory(distDir);
        await File.WriteAllTextAsync(existing, "not produced");
        if (directory)
        {
            Directory.CreateDirectory(git);
            await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/gh-pages");
        }
        else
        {
            await File.WriteAllTextAsync(git, "gitdir: ../.git/worktrees/dist");
        }

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains(".git", error.Message, StringComparison.Ordinal);
        Assert.Equal("not produced", await File.ReadAllTextAsync(existing));
        Assert.True(Path.Exists(git));
        Assert.False(File.Exists(Path.Combine(distDir, "index.html")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutputDirectoryContainingANestedRepository_IsRefusedBeforeAnythingIsRemoved(bool directory)
    {
        var root = CreateSiteRoot("nested-git-output");
        await BuildAsync(root);
        var distDir = Path.Combine(root, "dist");
        var git = Path.Combine(distDir, "blog", ".git");
        var post = Path.Combine(distDir, "blog", "post.md");
        var stray = Path.Combine(distDir, "stray.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(git)!);
        if (directory)
        {
            Directory.CreateDirectory(git);
            await File.WriteAllTextAsync(Path.Combine(git, "HEAD"), "ref: refs/heads/main");
        }
        else
        {
            await File.WriteAllTextAsync(git, "gitdir: ../../.git/modules/blog");
        }
        await File.WriteAllTextAsync(post, "not produced");
        await File.WriteAllTextAsync(stray, "not produced");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains("blog/.git", error.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(directory ? Path.Combine(git, "HEAD") : git));
        Assert.Equal("not produced", await File.ReadAllTextAsync(post));
        Assert.Equal("not produced", await File.ReadAllTextAsync(stray));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OutputLinks_AreRemovedWithoutTouchingWhatTheyPointTo(bool directoryLink)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("output-link");
        await BuildAsync(root);
        var outside = Path.Combine(_testDir, "outside");
        var photo = Path.Combine(outside, "photo.jpg");
        var nested = Path.Combine(outside, "nested", "photo.jpg");
        var empty = Path.Combine(outside, "empty");
        Directory.CreateDirectory(Path.GetDirectoryName(nested)!);
        Directory.CreateDirectory(empty);
        await File.WriteAllTextAsync(photo, "keep");
        await File.WriteAllTextAsync(nested, "keep");
        var link = Path.Combine(root, "dist", "linked");
        if (directoryLink) { Directory.CreateSymbolicLink(link, outside); }
        else { File.CreateSymbolicLink(link, photo); }

        await BuildAsync(root);

        Assert.False(Path.Exists(link));
        Assert.Equal("keep", await File.ReadAllTextAsync(photo));
        Assert.Equal("keep", await File.ReadAllTextAsync(nested));
        Assert.True(Directory.Exists(empty));
    }

    [Fact]
    public async Task OutputLinkWhereTheSiteWrites_IsRefusedBeforeAnythingIsRemoved()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("output-link-written");
        var distDir = Path.Combine(root, "dist");
        var outside = Path.Combine(_testDir, "outside-md");
        var stray = Path.Combine(distDir, "stray.txt");
        var link = Path.Combine(distDir, "md");
        Directory.CreateDirectory(outside);
        await BuildAsync(root);
        Directory.Delete(link, recursive: true);
        await File.WriteAllTextAsync(stray, "not produced");
        Directory.CreateSymbolicLink(link, outside);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Contains("'md'", error.Message, StringComparison.Ordinal);
        Assert.Equal(outside, new DirectoryInfo(link).LinkTarget);
        Assert.Equal("not produced", await File.ReadAllTextAsync(stray));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MarkedOutputReachedThroughALink_IsRefusedBeforeAnythingIsRemoved(bool linkMarker)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("marked-output-link");
        var distDir = Path.Combine(root, "dist");
        var outside = Path.Combine(_testDir, "outside-output");
        await BuildAsync(root);
        var link = linkMarker ? Path.Combine(distDir, ".kiji-output") : distDir;
        Directory.Move(link, outside);
        Directory.CreateSymbolicLink(link, outside);
        var stray = Path.Combine(distDir, "stray.txt");
        await File.WriteAllTextAsync(stray, "not produced");

        await Assert.ThrowsAsync<InvalidOperationException>(() => BuildAsync(root));

        Assert.Equal(outside, new DirectoryInfo(link).LinkTarget);
        Assert.Equal("not produced", await File.ReadAllTextAsync(stray));
    }

    [Fact]
    public async Task DerivedOutputs_AreKeptOnlyWhileListedForTheOutputDirectory()
    {
        var root = CreateSiteRoot("derived");
        var distDir = Path.Combine(root, "dist");
        var list = Path.Combine(root, "obj", "derived-outputs.txt");
        await BuildAsync(root, derivedOutputs: list);
        var compressed = Path.Combine(distDir, "index.html.gz");
        var nested = Path.Combine(distDir, "md", "stable", "index.html.br");
        var listedForAnotherOutput = Path.Combine(distDir, "index.html.br");
        foreach (var file in new[] { compressed, nested, listedForAnotherOutput })
        {
            await File.WriteAllTextAsync(file, "derived");
        }
        Directory.CreateDirectory(Path.GetDirectoryName(list)!);
        await File.WriteAllLinesAsync(list, [compressed, nested, Path.Combine(root, "other-dist", "index.html.br")]);

        await BuildAsync(root, derivedOutputs: list);

        Assert.Equal("derived", await File.ReadAllTextAsync(compressed));
        Assert.Equal("derived", await File.ReadAllTextAsync(nested));
        Assert.False(File.Exists(listedForAnotherOutput));

        File.Delete(list);
        await BuildAsync(root, derivedOutputs: list);

        Assert.False(File.Exists(compressed));
        Assert.False(File.Exists(nested));
    }

    [Fact]
    public async Task DerivedOutputs_ModifiedAfterTheListWasWritten_AreRemoved()
    {
        var root = CreateSiteRoot("derived-modified");
        var distDir = Path.Combine(root, "dist");
        var list = Path.Combine(root, "obj", "derived-outputs.txt");
        await BuildAsync(root, derivedOutputs: list);
        var unchanged = Path.Combine(distDir, "index.html.gz");
        var edited = Path.Combine(distDir, "index.html.br");
        var producedBySite = Path.Combine(distDir, "app.css");
        await File.WriteAllTextAsync(unchanged, "derived");
        await File.WriteAllTextAsync(edited, "edited");
        Directory.CreateDirectory(Path.GetDirectoryName(list)!);
        await File.WriteAllLinesAsync(list, [unchanged, edited, producedBySite]);
        var listed = DateTime.UtcNow.AddHours(-1);
        File.SetLastWriteTimeUtc(list, listed);
        File.SetLastWriteTimeUtc(unchanged, listed);
        File.SetLastWriteTimeUtc(edited, listed.AddMinutes(1));

        await BuildAsync(root, derivedOutputs: list);

        Assert.Equal("derived", await File.ReadAllTextAsync(unchanged));
        Assert.False(File.Exists(edited));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DerivedOutputs_StopListingAFileTheSiteNowProduces(bool newOutputDirectory)
    {
        var root = CreateSiteRoot("derived-produced");
        var distDir = Path.Combine(root, "dist");
        var list = Path.Combine(root, "obj", "derived-outputs.txt");
        await BuildAsync(root, derivedOutputs: list);
        var worker = Path.Combine(distDir, "service-worker.js");
        var compressed = Path.Combine(distDir, "index.html.gz");
        await File.WriteAllTextAsync(worker, "published worker");
        await File.WriteAllTextAsync(compressed, "derived");
        Directory.CreateDirectory(Path.GetDirectoryName(list)!);
        await File.WriteAllLinesAsync(list, [worker, compressed]);
        await File.WriteAllTextAsync(Path.Combine(root, "static", "service-worker.js"), "static worker");
        if (newOutputDirectory) { Directory.Delete(distDir, recursive: true); }

        await BuildAsync(root, derivedOutputs: list);

        Assert.Equal("static worker", await File.ReadAllTextAsync(worker));
        Assert.Equal([compressed], await File.ReadAllLinesAsync(list));
    }

    [Fact]
    public async Task IncrementalBuild_ChangedPost_MatchesFromScratchBuild()
    {
        var incrementalRoot = CreateSiteRoot("incremental");
        await BuildAsync(incrementalRoot);

        var unchangedPage = Path.Combine(incrementalRoot, "dist", "md", "stable", "index.html");
        var unchangedStampBefore = File.GetLastWriteTimeUtc(unchangedPage);

        await WritePostAsync(incrementalRoot, "changing", "Changing Reloaded", "Updated body text.");
        await BuildAsync(incrementalRoot);

        var changedHtml = await File.ReadAllTextAsync(Path.Combine(incrementalRoot, "dist", "md", "changing", "index.html"));
        Assert.Contains("Updated body text.", changedHtml, StringComparison.Ordinal);
        Assert.Equal(unchangedStampBefore, File.GetLastWriteTimeUtc(unchangedPage));

        var scratchRoot = CreateSiteRoot("scratch");
        await WritePostAsync(scratchRoot, "changing", "Changing Reloaded", "Updated body text.");
        await BuildAsync(scratchRoot);

        AssertDirectoriesIdentical(Path.Combine(scratchRoot, "dist"), Path.Combine(incrementalRoot, "dist"));
    }

    [Fact]
    public async Task MissingCache_RendersPagesButPreservesIdenticalFiles_AndRepairsDamage()
    {
        var root = CreateSiteRoot("missing-cache");
        var renders = 0;
        void RecordRender() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, RecordRender);
        var firstRenders = renders;
        var page = Path.Combine(root, "dist", "md", "stable", "index.html");
        var manifest = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var original = await File.ReadAllBytesAsync(page);
        var stamp = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(page, stamp);
        File.Delete(manifest);
        await BuildAsync(root, RecordRender);
        Assert.Equal(firstRenders * 2, renders);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(page));

        var damaged = (byte[])original.Clone();
        damaged[0] ^= 1;
        await File.WriteAllBytesAsync(page, damaged);
        File.SetLastWriteTimeUtc(page, stamp);
        File.Delete(manifest);
        await BuildAsync(root, RecordRender);
        Assert.Equal(firstRenders * 3, renders);
        Assert.Equal(original, await File.ReadAllBytesAsync(page));
        Assert.NotEqual(stamp, File.GetLastWriteTimeUtc(page));
    }

    [Fact]
    public async Task IncrementalBuild_RemovedPost_DeletesOrphanedOutput()
    {
        var root = CreateSiteRoot("site");
        await BuildAsync(root);

        var removedPage = Path.Combine(root, "dist", "md", "changing", "index.html");
        Assert.True(File.Exists(removedPage));

        File.Delete(Path.Combine(root, "content", "changing.md"));
        await BuildAsync(root);

        Assert.False(File.Exists(removedPage));
        Assert.False(Directory.Exists(Path.Combine(root, "dist", "md", "changing")));
        Assert.True(File.Exists(Path.Combine(root, "dist", "md", "stable", "index.html")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnedOutput_UsesStampWithoutChangingCachedBytes(bool preserveStamp)
    {
        var root = CreateSiteRoot("site");
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, Record);
        var initialRenders = renders;

        var pagePath = Path.Combine(root, "dist", "md", "stable", "index.html");
        var original = await File.ReadAllBytesAsync(pagePath);
        var stamp = File.GetLastWriteTimeUtc(pagePath);
        var damaged = original.ToArray();
        damaged[0] ^= 1;
        await File.WriteAllBytesAsync(pagePath, damaged);
        File.SetLastWriteTimeUtc(pagePath, preserveStamp ? stamp : stamp.AddMinutes(-1));

        await BuildAsync(root, Record);

        Assert.Equal(initialRenders, renders);
        Assert.Equal(preserveStamp ? damaged : original, await File.ReadAllBytesAsync(pagePath));
        File.Delete(pagePath);
        await BuildAsync(root, Record);
        Assert.Equal(initialRenders, renders);
        Assert.Equal(original, await File.ReadAllBytesAsync(pagePath));
    }

    [Fact]
    public async Task InputChangedDuringRendering_DoesNotReplaceSuccessfulManifest()
    {
        var root = CreateSiteRoot("changed-during-render");
        await BuildAsync(root);
        var manifestPath = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var manifest = await File.ReadAllBytesAsync(manifestPath);
        await WritePostAsync(root, "stable", "Stable Post", "Body before rendering.");
        var changed = 0;
        await Assert.ThrowsAnyAsync<Exception>(() => BuildAsync(root, () =>
        {
            if (Interlocked.Exchange(ref changed, 1) == 0)
            {
                var input = Path.Combine(root, "content", "stable.md");
                var stamp = File.GetLastWriteTimeUtc(input);
                File.WriteAllText(input, File.ReadAllText(input).Replace("Body before rendering.", "Body during rendering.", StringComparison.Ordinal));
                File.SetLastWriteTimeUtc(input, stamp);
            }
        }));
        Assert.Equal(manifest, await File.ReadAllBytesAsync(manifestPath));
        await BuildAsync(root);
        Assert.Contains("Body during rendering.", await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "stable", "index.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task IncrementalBuild_StaticFiles_CopiesOnlyChanges()
    {
        var root = CreateSiteRoot("site");
        await BuildAsync(root);

        var existingDest = Path.Combine(root, "dist", "app.css");
        var stampBefore = File.GetLastWriteTimeUtc(existingDest);

        await File.WriteAllTextAsync(Path.Combine(root, "static", "extra.txt"), "new static file");
        await BuildAsync(root);

        Assert.Equal(stampBefore, File.GetLastWriteTimeUtc(existingDest));
        Assert.True(File.Exists(Path.Combine(root, "dist", "extra.txt")));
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

        await WriteMarkdownAsync(root, Path.Combine("posts", "first"), "First Post", "Post body.");
        await WriteMarkdownAsync(root, Path.Combine(notesDirectory, "alpha"), "Alpha Note", "Note body.");

        await BuildScopedAsync(root, notesDirectory);

        var notesIndex = Path.Combine(root, "dist", "notes", "all", "index.html");
        var postPage = Path.Combine(root, "dist", "md", "first", "index.html");
        var notesStampBefore = File.GetLastWriteTimeUtc(notesIndex);
        var manifestPath = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var before = System.Text.Json.JsonSerializer.Deserialize(
            await File.ReadAllTextAsync(manifestPath), BuildManifestJsonContext.Default.BuildManifest)!;
        var notesOutput = Path.GetRelativePath(Path.Combine(root, "dist"), notesIndex);

        await WriteMarkdownAsync(root, Path.Combine("posts", "first"), "First Post", "Edited post body.");
        await BuildScopedAsync(root, notesDirectory);

        Assert.Contains("Edited post body.", await File.ReadAllTextAsync(postPage), StringComparison.Ordinal);
        Assert.Equal(notesStampBefore, File.GetLastWriteTimeUtc(notesIndex));
        var after = System.Text.Json.JsonSerializer.Deserialize(
            await File.ReadAllTextAsync(manifestPath), BuildManifestJsonContext.Default.BuildManifest)!;
        Assert.Equal(
            before.Pages.Single(page => page.OutputRelativePath == notesOutput).Dependencies,
            after.Pages.Single(page => page.OutputRelativePath == notesOutput).Dependencies);

        await WriteMarkdownAsync(root, Path.Combine(notesDirectory, "beta"), "Beta Note", "Second note.");
        await BuildScopedAsync(root, notesDirectory);

        Assert.Contains("beta: Beta Note", await File.ReadAllTextAsync(notesIndex), StringComparison.Ordinal);
    }

    [Fact]
    public async Task IncrementalBuild_PageEnumeratingTheDictionary_ReRendersWhenAnotherPostChanges()
    {
        var root = CreateSiteRoot("related");
        await BuildRelatedAsync(root);

        var relatedPage = Path.Combine(root, "dist", "related", "stable", "index.html");
        var detailPage = Path.Combine(root, "dist", "md", "stable", "index.html");
        var relatedStampBefore = File.GetLastWriteTimeUtc(relatedPage);
        var detailStampBefore = File.GetLastWriteTimeUtc(detailPage);

        await WritePostAsync(root, "changing", "Changing Renamed", "Body.");
        await BuildRelatedAsync(root);

        Assert.Contains("Changing Renamed", await File.ReadAllTextAsync(relatedPage), StringComparison.Ordinal);
        Assert.NotEqual(relatedStampBefore, File.GetLastWriteTimeUtc(relatedPage));

        Assert.Equal(detailStampBefore, File.GetLastWriteTimeUtc(detailPage));
    }

    private static async Task BuildRelatedAsync(string root)
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(builder.GetSitePaths().ProjectDirectory, "static"));

        builder.AddMarkdownContent<FrontMatter>();
        builder.RegisterContent<Post>(static _ => []);
        builder.UseDefaultLayout<MainLayout>();
        TestArticleContents.MapTestAssemblyPages(builder);
        builder.UseNotFoundPage<NotFoundPage>();

        builder.AddPageParameters<PostPage>(static services => services.GetRequiredService<ContentCollection<Post>>()
            .Select(static post => new { post.Slug, ContentKey = post.Id }));

        builder.AddPageParameters<MarkdownPostTestPage>(static services => services
            .GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>()
            .Select(static post => new { Slug = Path.GetFileNameWithoutExtension(post.Id), ContentKey = post.Id }));
        builder.AddPageParameters<RelatedPostsTestPage>(static services => services
            .GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>()
            .Select(static post => new { Slug = Path.GetFileNameWithoutExtension(post.Id), ContentKey = post.Id }));

        await using var app = builder.BuildSite();
        await app.PublishAsync(Path.Combine(root, "dist"));
    }

    private static async Task BuildScopedAsync(string root, string notesDirectory)
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(builder.GetSitePaths().ProjectDirectory, "static"));

        builder.AddMarkdownContent<FrontMatter>(static options => options.Directory = "content/posts");
        builder.AddMarkdownContent<FrontMatter, ScopedNote>(
            select: ScopedNote.Create,
            configure: options => options.Directory = Path.Combine("content", notesDirectory));
        builder.RegisterContent<Post>(static _ => []);
        builder.UseDefaultLayout<MainLayout>();
        TestArticleContents.MapTestAssemblyPages(builder);
        builder.UseNotFoundPage<NotFoundPage>();
        builder.AddPageParameters<PostPage>(static services => services.GetRequiredService<ContentCollection<Post>>()
            .Select(static post => new { post.Slug, ContentKey = post.Id }));
        builder.AddPageParameters<MarkdownPostTestPage>(static services => services
            .GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>()
            .Select(static post => new { Slug = Path.GetFileNameWithoutExtension(post.Id), ContentKey = post.Id }));
        builder.AddPageParameters<ScopedNotesIndexPage>(static _ => [new { Kind = "all" }]);

        await using var app = builder.BuildSite();
        await app.PublishAsync(Path.Combine(root, "dist"));
    }

    private static async Task WriteMarkdownAsync(string root, string relativePath, string title, string body)
    {
        await File.WriteAllTextAsync(
            Path.Combine(root, "content", $"{relativePath}.md"),
            $"""
            ---
            title: {title}
            createdAt: 2026-03-18
            ---

            {body}
            """);
    }

    [Fact]
    public async Task CacheOnly_RestoresHtmlInDifferentCheckoutWithoutRendering()
    {
        var original = CreateSiteRoot("original");
        var moved = CreateSiteRoot("moved");
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        await BuildAsync(original, Record);
        CopyTree(Path.Combine(original, ".kiji"), Path.Combine(moved, ".kiji"));
        var count = renders;
        await BuildAsync(moved, Record);
        Assert.Equal(count, renders);
        AssertDirectoriesIdentical(Path.Combine(original, "dist"), Path.Combine(moved, "dist"));
    }

    [Fact]
    public async Task OutputStamps_AreNotTrustedInAnotherCheckout()
    {
        var original = CreateSiteRoot("stamp-original");
        var moved = CreateSiteRoot("stamp-moved");
        await BuildAsync(original);
        CopyTree(Path.Combine(original, ".kiji"), Path.Combine(moved, ".kiji"));
        CopyTree(Path.Combine(original, "dist"), Path.Combine(moved, "dist"));
        var relative = Path.Combine("dist", "md", "stable", "index.html");
        var bytes = File.ReadAllBytes(Path.Combine(moved, relative));
        bytes[0] ^= 1;
        File.WriteAllBytes(Path.Combine(moved, relative), bytes);
        File.SetLastWriteTimeUtc(Path.Combine(moved, relative), File.GetLastWriteTimeUtc(Path.Combine(original, relative)));
        var renders = 0;
        await BuildAsync(moved, () => Interlocked.Increment(ref renders));
        Assert.Equal(0, renders);
        AssertDirectoriesIdentical(Path.Combine(original, "dist"), Path.Combine(moved, "dist"));
    }

    [Fact]
    public async Task UnchangedBuild_PreservesManifest_AndRestoreOnlyUpdatesStamps()
    {
        var root = CreateSiteRoot("unchanged-cache");
        await BuildAsync(root);
        await WritePostAsync(root, "stable", "Edited", "Updated before the no-change check.");
        await BuildAsync(root);
        var path = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var bytes = await File.ReadAllBytesAsync(path);
        var stamp = new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);
        await BuildAsync(root);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        var htmlFile = (await ReadCacheManifest(root)).HtmlFile;
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await BuildAsync(root);
        Assert.Equal(htmlFile, (await ReadCacheManifest(root)).HtmlFile);
        bytes = await File.ReadAllBytesAsync(path);
        File.SetLastWriteTimeUtc(path, stamp);
        await BuildAsync(root);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path));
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task MissingAndCorruptCachedHtml_RegeneratesOnlyAffectedPage(bool missing, bool keepOutput)
    {
        var root = CreateSiteRoot("damaged");
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, Record);
        var manifest = await ReadCacheManifest(root);
        var stable = manifest.Pages.Single(p => p.RoutePath == "/md/stable/");
        var cache = Path.Combine(root, ".kiji", "cache");
        if (missing)
        {
            stable.HtmlOffset = int.MaxValue;
            await File.WriteAllBytesAsync(Path.Combine(cache, "manifest.json"), System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
                manifest, BuildManifestJsonContext.Default.BuildManifest));
        }
        else
        {
            var bundlePath = Path.Combine(cache, manifest.HtmlFile);
            var bytes = await File.ReadAllBytesAsync(bundlePath);
            bytes[stable.HtmlOffset] ^= 1;
            await File.WriteAllBytesAsync(bundlePath, bytes);
        }
        if (!keepOutput) { Directory.Delete(Path.Combine(root, "dist"), recursive: true); }
        var count = renders;
        await BuildAsync(root, Record);
        Assert.Equal(count + 1, renders);
        var repaired = (await ReadCacheManifest(root)).Pages.Single(page => page.RoutePath == stable.RoutePath);
        Assert.Equal(stable.OutputHash, BuildFingerprint.HashBytes(repaired.Html!.Value.Span));
    }

    [Fact]
    public async Task MissingHtmlBundle_RebuildsAndMatchesCleanOutput()
    {
        var root = CreateSiteRoot("missing-bundle");
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        await BuildAsync(root, Record);
        var count = renders;
        var manifest = await ReadCacheManifest(root);
        File.Delete(Path.Combine(root, ".kiji", "cache", manifest.HtmlFile));
        await BuildAsync(root, Record);
        Assert.Equal(count * 2, renders);
        var clean = CreateSiteRoot("clean-bundle");
        await BuildAsync(clean);
        AssertDirectoriesIdentical(Path.Combine(clean, "dist"), Path.Combine(root, "dist"));
    }

    [Fact]
    public async Task FailedBuild_KeepsPreviousManifestAndCanRecover()
    {
        var root = CreateSiteRoot("failed");
        await BuildAsync(root);
        var path = Path.Combine(root, ".kiji", "cache", "manifest.json");
        var previous = await File.ReadAllBytesAsync(path);
        await WritePostAsync(root, "stable", "Changed", "Changed body.");
        await Assert.ThrowsAnyAsync<Exception>(() => BuildAsync(root, () => throw new InvalidOperationException("render failed")));
        Assert.Equal(previous, await File.ReadAllBytesAsync(path));
        await BuildAsync(root);
        Assert.Contains("Changed body.", await File.ReadAllTextAsync(Path.Combine(root, "dist", "md", "stable", "index.html")), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FailedBuild_KeepsPreviousSitemap()
    {
        var root = CreateSiteRoot("failed-sitemap");
        async Task PublishAsync(Action? onRender = null)
        {
            var builder = CreateBuilder(root, onRender);
            builder.AddSitemap();
            await using var app = builder.BuildSite();
            await app.PublishAsync(Path.Combine(root, "dist"));
        }

        await PublishAsync();
        var path = Path.Combine(root, "dist", "sitemap.xml");
        var previous = await File.ReadAllBytesAsync(path);
        await WritePostAsync(root, "added", "Added", "Added body.");
        await Assert.ThrowsAnyAsync<Exception>(() => PublishAsync(() => throw new InvalidOperationException("render failed")));
        Assert.Equal(previous, await File.ReadAllBytesAsync(path));
        await PublishAsync();
        Assert.Contains("/md/added/", await File.ReadAllTextAsync(path), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuccessfulBuild_ReplacesCachedHtmlAndCollectsRetiredBlobs()
    {
        var root = CreateSiteRoot("collection");
        await BuildAsync(root);
        var cache = Path.Combine(root, ".kiji", "cache");
        Directory.CreateDirectory(Path.Combine(cache, "pages"));
        await File.WriteAllTextAsync(Path.Combine(cache, "pages", "retired"), "old cache format");
        var retiredManifest = Path.Combine(cache, "build-manifest.json");
        await File.WriteAllTextAsync(retiredManifest, "obsolete");
        for (var iteration = 0; iteration < 2; iteration++)
        {
            await WritePostAsync(root, "stable", "Revision " + iteration, "New body " + iteration);
            await BuildAsync(root);
            var manifest = await ReadCacheManifest(root);
            Assert.False(Directory.Exists(Path.Combine(cache, "pages")));
            Assert.False(File.Exists(retiredManifest));
            foreach (var page in manifest.Pages)
            {
                Assert.Equal(page.OutputHash, BuildFingerprint.HashBytes(page.Html!.Value.Span));
                Assert.Equal(page.Html.Value.ToArray(), await File.ReadAllBytesAsync(Path.Combine(root, "dist", page.OutputRelativePath)));
            }
            Assert.Single(Directory.GetFiles(cache, "html-*.bin"));
        }
    }

    [Fact]
    public async Task SharedImages_TrackAllReferrersRestoreRepairAndCollectOnlyAfterLastReference()
    {
        var root = CreateSiteRoot("shared-images");
        var imagePath = Path.Combine(root, "content", "shared", "photo.png");
        Directory.CreateDirectory(Path.GetDirectoryName(imagePath)!);
        Directory.CreateDirectory(Path.Combine(root, "content", "a"));
        Directory.CreateDirectory(Path.Combine(root, "content", "b"));
        await WritePostAsync(root, "a/first", "First", "![Photo](../shared/photo.png)");
        await WritePostAsync(root, "b/second", "Second", "![Photo](../shared/./photo.png)");
        WriteImage(SkiaSharp.SKColors.Red);
        var renders = 0;
        await using var site = CreateBuilder(root, () => Interlocked.Increment(ref renders)).BuildSite();
        await site.PublishAsync("dist");
        var initialRenders = renders;
        var manifest = await ReadCacheManifest(root);
        var pages = manifest.Pages.Where(page => page.AdditionalOutputs.Count > 0).ToArray();
        Assert.Equal(2, pages.Length);
        Assert.Equal(pages[0].AdditionalOutputs.Select(output => output.RelativePath),
            pages[1].AdditionalOutputs.Select(output => output.RelativePath));
        Assert.Equal(4, Directory.GetFiles(Path.Combine(root, "dist"), "*.webp", SearchOption.AllDirectories).Length);
        var oldPaths = pages[0].AdditionalOutputs.Select(output => Path.Combine(root, "dist", output.RelativePath)).ToArray();
        foreach (var page in pages)
        {
            var html = await File.ReadAllTextAsync(Path.Combine(root, "dist", page.OutputRelativePath));
            Assert.All(page.AdditionalOutputs, output =>
                Assert.Contains("/" + output.RelativePath.Replace('\\', '/'), html, StringComparison.Ordinal));
        }
        await site.PublishAsync("dist");
        Assert.Equal(initialRenders, renders);
        var initialOutput = SnapshotDirectory(Path.Combine(root, "dist"));
        var damaged = pages[0].AdditionalOutputs[0];
        await File.WriteAllTextAsync(Path.Combine(root, ".kiji", "cache", "images", damaged.Hash), "broken");
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await site.PublishAsync("dist");
        Assert.Equal(initialRenders, renders);
        var restored = SnapshotDirectory(Path.Combine(root, "dist"));
        Assert.Equal(initialOutput.Keys.Order(), restored.Keys.Order());
        foreach (var (path, entry) in initialOutput) { Assert.Equal(entry.Bytes, restored[path].Bytes); }

        WriteImage(SkiaSharp.SKColors.Blue);
        await site.PublishAsync("dist");
        Assert.Equal(initialRenders + 2, renders);
        Assert.All(oldPaths, path => Assert.False(File.Exists(path)));
        Assert.Equal(4, Directory.GetFiles(Path.Combine(root, "dist"), "*.webp", SearchOption.AllDirectories).Length);
        var updated = SnapshotDirectory(Path.Combine(root, "dist"));
        Directory.Delete(Path.Combine(root, ".kiji", "cache"), recursive: true);
        await site.PublishAsync("dist");
        var clean = SnapshotDirectory(Path.Combine(root, "dist"));
        Assert.Equal(updated.Keys.Order(), clean.Keys.Order());
        foreach (var (path, entry) in updated) { Assert.Equal(entry.Bytes, clean[path].Bytes); }

        File.Delete(Path.Combine(root, "content", "a", "first.md"));
        await site.PublishAsync("dist");
        Assert.Equal(4, Directory.GetFiles(Path.Combine(root, "dist"), "*.webp", SearchOption.AllDirectories).Length);
        File.Delete(Path.Combine(root, "content", "b", "second.md"));
        await site.PublishAsync("dist");
        Assert.Empty(Directory.GetFiles(Path.Combine(root, "dist"), "*.webp", SearchOption.AllDirectories));

        void WriteImage(SkiaSharp.SKColor color)
        {
            using var bitmap = new SkiaSharp.SKBitmap(1200, 800);
            bitmap.Erase(color);
            using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(imagePath, encoded.ToArray());
        }
    }

    [Theory]
    [InlineData("Photo.png", "photo.png")]
    [InlineData("σ.png", "ς.png")]
    public async Task CaseDistinctImageInputs_InvalidateIndependentlyAndShareIdenticalVariants(string firstName, string secondName)
    {
        var root = CreateSiteRoot("case-distinct-images");
        var upper = Path.Combine(root, "content", firstName);
        var lower = Path.Combine(root, "content", secondName);
        WriteImage(upper, SkiaSharp.SKColors.Red);
        Assert.SkipWhen(File.Exists(lower), "This filesystem aliases the two image names.");
        WriteImage(lower, SkiaSharp.SKColors.Red);
        await WritePostAsync(root, "stable", "Images", $"![First]({firstName})\n\n![Second]({secondName})");
        var renders = 0;
        await using var site = CreateBuilder(root, () => Interlocked.Increment(ref renders)).BuildSite();
        await site.PublishAsync("dist");
        var firstRenders = renders;
        var manifest = await ReadCacheManifest(root);
        var page = manifest.Pages.Single(page => page.RoutePath == "/md/stable/");
        Assert.Contains(page.Dependencies, dependency => dependency.Key == "content/" + firstName);
        Assert.Contains(page.Dependencies, dependency => dependency.Key == "content/" + secondName);
        Assert.Single(page.AdditionalOutputs);
        WriteImage(lower, SkiaSharp.SKColors.Blue);
        await site.PublishAsync("dist");
        Assert.Equal(firstRenders + 1, renders);
        page = (await ReadCacheManifest(root)).Pages.Single(page => page.RoutePath == "/md/stable/");
        Assert.Equal(2, page.AdditionalOutputs.Count);
        var expected = SnapshotDirectory(Path.Combine(root, "dist"));
        Directory.Delete(Path.Combine(root, ".kiji", "cache"), recursive: true);
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await site.PublishAsync("dist");
        var clean = SnapshotDirectory(Path.Combine(root, "dist"));
        Assert.Equal(expected.Keys.Order(), clean.Keys.Order());
        foreach (var (path, entry) in expected) { Assert.Equal(entry.Bytes, clean[path].Bytes); }

        static void WriteImage(string path, SkiaSharp.SKColor color)
        {
            using var bitmap = new SkiaSharp.SKBitmap(32, 32);
            bitmap.Erase(color);
            using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(path, encoded.ToArray());
        }
    }

    [Fact]
    public async Task SharedCustomImages_KeepCarriedVersionsWhenARecipeIsRegenerated()
    {
        var root = CreateSiteRoot("varying-shared-images");
        await WritePostAsync(root, "stable", "Stable", "![Photo](source.png)");
        await WritePostAsync(root, "changing", "Changing", "![Photo](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1, 2, 3]);
        var processor = new TestSite.PageServices.VaryingImageProcessor();
        var renders = 0;
        var builder = CreateBuilder(root, () => Interlocked.Increment(ref renders));
        builder.Services.AddSingleton<IImageProcessor>(processor);
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        Assert.Equal(1, processor.Calls);
        var initial = await ReadCacheManifest(root);
        var carried = initial.Pages.Single(page => page.RoutePath == "/md/stable/");
        var oldImage = Assert.Single(carried.AdditionalOutputs);
        var original = await File.ReadAllBytesAsync(Path.Combine(root, "dist", oldImage.RelativePath));
        var firstRenders = renders;
        Directory.Delete(Path.Combine(root, ".kiji", "cache", "image-records"), recursive: true);
        await WritePostAsync(root, "changing", "Changing", "Updated body.\n\n![Photo](source.png)");
        await site.PublishAsync("dist");
        Assert.Equal(firstRenders + 1, renders);
        Assert.Equal(2, processor.Calls);
        var updated = await ReadCacheManifest(root);
        Assert.True(updated.IsValid());
        var changed = updated.Pages.Single(page => page.RoutePath == "/md/changing/");
        Assert.NotEqual(oldImage.RelativePath, Assert.Single(changed.AdditionalOutputs).RelativePath);
        Assert.Equal(original, await File.ReadAllBytesAsync(Path.Combine(root, "dist", oldImage.RelativePath)));
        foreach (var page in updated.Pages.Where(page => page.AdditionalOutputs.Count > 0))
        {
            var html = await File.ReadAllTextAsync(Path.Combine(root, "dist", page.OutputRelativePath));
            foreach (var output in page.AdditionalOutputs)
            {
                Assert.Equal(output.Hash, BuildFingerprint.HashFile(Path.Combine(root, "dist", output.RelativePath)));
                Assert.Contains(output.RelativePath.Replace('\\', '/'), html, StringComparison.Ordinal);
            }
        }
        await site.PublishAsync("dist");
        Assert.Equal(firstRenders + 1, renders);
        Assert.Equal(2, processor.Calls);
    }

    [Theory]
    [InlineData("absolute")]
    [InlineData("relative")]
    [InlineData("linked-root")]
    public async Task ExternalContentWithImages_RendersWithoutPortablePageRecipes(string rootKind)
    {
        Assert.SkipWhen(rootKind == "linked-root" && OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("external-site");
        var external = CreateSiteRoot("external-content");
        await WritePostAsync(external, "stable", "External image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(external, "content", "source.png"), [1, 2, 3]);
        var directory = Path.Combine(external, "content");
        if (rootKind == "relative") { directory = Path.GetRelativePath(root, directory); }
        if (rootKind == "linked-root")
        {
            directory = Path.Combine(root, "linked-content");
            Directory.CreateSymbolicLink(directory, Path.Combine(external, "content"));
        }
        var builder = CreateBuilder(root, directory: directory);
        builder.Services.AddSingleton<IImageProcessor, TrackingImageProcessor>();
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        var page = (await ReadCacheManifest(root)).Pages.Single(page => page.RoutePath == "/md/stable/");
        if (rootKind != "linked-root")
        {
            Assert.Null(page.ParametersHash);
            Assert.Empty(page.ImageRequests);
        }
        Assert.Single(page.AdditionalOutputs);
        Assert.Contains("/_images/", await File.ReadAllTextAsync(Path.Combine(root, "dist", page.OutputRelativePath)), StringComparison.Ordinal);
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await site.PublishAsync("dist");
        Assert.True(File.Exists(Path.Combine(root, "dist", page.AdditionalOutputs[0].RelativePath)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CachedImages_RejectReplacedLinksWithAndWithoutRepair(bool repair)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("cached-image-link");
        var source = Path.Combine(root, "content", "source.png");
        var target = Path.Combine(_testDir, "outside.png");
        await File.WriteAllBytesAsync(source, [1, 2, 3]);
        File.Copy(source, target);
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        var builder = CreateBuilder(root);
        builder.Services.AddSingleton<IImageProcessor, TrackingImageProcessor>();
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        File.Delete(source);
        File.CreateSymbolicLink(source, target);
        if (repair)
        {
            Directory.Delete(Path.Combine(root, "dist"), recursive: true);
            Directory.Delete(Path.Combine(root, ".kiji", "cache", "images"), recursive: true);
        }
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => site.PublishAsync("dist"));
        Assert.Contains("symbolic links", exception.Message, StringComparison.Ordinal);
        Assert.Contains("/md/stable/", exception.Message, StringComparison.Ordinal);
        Assert.Contains("stable.md", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnixBackslashInSourceDirectory_PublishesAndRestoresImages()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Backslashes are Windows path separators.");
        var root = CreateSiteRoot("backslash-source");
        var directory = Path.Combine(root, "content", @"notes\2024");
        Directory.CreateDirectory(directory);
        await File.WriteAllTextAsync(Path.Combine(directory, "index.md"), "---\ntitle: Notes\n---\n![Image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(directory, "source.png"), [1, 2, 3]);
        var builder = CreateBuilder(root);
        builder.Services.AddSingleton<IImageProcessor, TrackingImageProcessor>();
        await using var site = builder.BuildSite();
        await site.PublishAsync("dist");
        var expected = SnapshotDirectory(Path.Combine(root, "dist"));
        await site.PublishAsync("dist");
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await site.PublishAsync("dist");
        var restored = SnapshotDirectory(Path.Combine(root, "dist"));
        Assert.Equal(expected.Keys.Order(), restored.Keys.Order());
        foreach (var (path, entry) in expected) { Assert.Equal(entry.Bytes, restored[path].Bytes); }
    }

    [Theory]
    [InlineData("/kiji/")]
    [InlineData("/%E6%97%A5%E6%9C%AC/")]
    public async Task DevelopmentBuiltInImages_ReusesVariantsAcrossReloadAndRestart(string basePath)
    {
        var root = CreateSiteRoot("dev-reuse-images");
        await WritePostAsync(root, "stable", "Image", "![Image](source.png)");
        var source = Path.Combine(root, "content", "source.png");
        using (var bitmap = new SkiaSharp.SKBitmap(700, 400))
        using (var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100)) { File.WriteAllBytes(source, encoded.ToArray()); }
        var count = 0;
        var processor = new ImageProcessor { BeforeEncodeAsync = (_, _) => { Interlocked.Increment(ref count); return Task.CompletedTask; } };
        for (var start = 0; start < 2; start++)
        {
            var builder = CreateBuilder(root, serve: true);
            builder.UseSiteInfo(new SiteInfo { Name = "Images", BaseUrl = new Uri("https://example.com" + basePath) });
            builder.Services.AddSingleton<IImageProcessor>(_ => processor);
            await using var app = builder.BuildSite();
            var work = Path.Combine(root, ".kiji", "dev-work", "abandoned");
            Directory.CreateDirectory(work);
            await File.WriteAllTextAsync(Path.Combine(work, "unfinished"), "interrupted generation");
            var (server, web) = await app.StartDevServerAsync(TestUrls.EphemeralPort, CancellationToken.None);
            await using (server)
            {
                Assert.False(Directory.Exists(work));
                using var client = new HttpClient { BaseAddress = new Uri(web.Urls.First()) };
                var first = await client.GetStringAsync(basePath + "md/stable/");
                var expectedCount = count;
                Assert.Equal(3, expectedCount);
                var stamps = SnapshotDirectory(Path.Combine(root, ".kiji", "dev-site", "_images"));
                await server.ReloadAfterCodeUpdateAsync();
                Assert.Equal(first, await client.GetStringAsync(basePath + "md/stable/"));
                Assert.Equal(expectedCount, count);
                using var socket = new System.Net.WebSockets.ClientWebSocket();
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await socket.ConnectAsync(new UriBuilder(client.BaseAddress) { Scheme = "ws", Path = basePath + "_kiji/reload" }.Uri, timeout.Token);
                var reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
                await WritePostAsync(root, "stable", "Image", $"Saved {start}.\n\n![Image](source.png)");
                await reload;
                var saved = await client.GetStringAsync(basePath + "md/stable/");
                Assert.Contains($"Saved {start}.", saved, StringComparison.Ordinal);
                Assert.Equal(ImageSource(first), ImageSource(saved));
                Assert.Equal(expectedCount, count);
                await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, null, timeout.Token);
                foreach (var (path, entry) in stamps)
                { Assert.Equal(entry.LastWriteTimeUtc, File.GetLastWriteTimeUtc(Path.Combine(root, ".kiji", "dev-site", "_images", path))); }
                await web.StopAsync();
            }
        }
    }

    [Theory]
    [InlineData("/kiji/")]
    [InlineData("/%E6%97%A5%E6%9C%AC/")]
    public async Task DevelopmentCustomImages_CollectRetiredVariantsOnReload(string basePath)
    {
        var root = CreateSiteRoot("dev-custom-images");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1]);
        var builder = CreateBuilder(root, serve: true);
        builder.UseSiteInfo(new SiteInfo { Name = "Images", BaseUrl = new Uri("https://example.com" + basePath) });
        builder.Services.AddSingleton<IImageProcessor, TestSite.PageServices.VaryingImageProcessor>();
        await using var app = builder.BuildSite();
        var (server, web) = await app.StartDevServerAsync(TestUrls.EphemeralPort, CancellationToken.None);
        await using (server)
        {
            using var client = new HttpClient { BaseAddress = new Uri(web.Urls.First()) };
            var images = Path.Combine(root, ".kiji", "dev-site", "_images");
            var previous = ImageSource(await client.GetStringAsync(basePath + "md/stable/"));
            for (var index = 0; index < 3; index++)
            {
                await server.ReloadAfterCodeUpdateAsync();
                var current = ImageSource(await client.GetStringAsync(basePath + "md/stable/"));
                Assert.NotEqual(previous, current);
                Assert.NotEmpty(await client.GetByteArrayAsync(current));
                Assert.Single(Directory.GetFiles(images, "*", SearchOption.AllDirectories));
                previous = current;
            }
            await web.StopAsync();
        }
    }

    [Fact]
    public async Task DevelopmentImageCleanupFailure_DoesNotPreventRefreshAndRetries()
    {
        var root = CreateSiteRoot("dev-locked-images");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1]);
        var builder = CreateBuilder(root, serve: true);
        builder.Services.AddSingleton<IImageProcessor, TestSite.PageServices.VaryingImageProcessor>();
        await using var app = builder.BuildSite();
        var (server, web) = await app.StartDevServerAsync(TestUrls.EphemeralPort, CancellationToken.None);
        await using (server)
        {
            using var client = new HttpClient { BaseAddress = new Uri(web.Urls.First()) };
            var first = ImageSource(await client.GetStringAsync("/md/stable/"));
            var path = Path.Combine(root, ".kiji", "dev-site", first.TrimStart('/').Replace('/', Path.DirectorySeparatorChar));
            File.Delete(path);
            Directory.CreateDirectory(path);
            await server.ReloadAfterCodeUpdateAsync();
            var second = ImageSource(await client.GetStringAsync("/md/stable/"));
            Assert.NotEqual(first, second);
            Assert.NotEmpty(await client.GetByteArrayAsync(second));
            Assert.True(Directory.Exists(path));
            Directory.Delete(path);
            await File.WriteAllTextAsync(path, "retired file is now deletable");
            await server.ReloadAfterCodeUpdateAsync();
            Assert.NotEmpty(await client.GetStringAsync("/md/stable/"));
            Assert.False(File.Exists(path));
            await web.StopAsync();
        }
    }

    [Theory]
    [InlineData("/kiji/", "local")]
    [InlineData("/kiji/", "external")]
    [InlineData("/kiji/", "linked")]
    [InlineData("/%E6%97%A5%E6%9C%AC/", "local")]
    [InlineData("/%E6%97%A5%E6%9C%AC/", "external")]
    [InlineData("/%E6%97%A5%E6%9C%AC/", "linked")]
    public async Task DevelopmentImages_ReloadSharedVariantsUnderBasePathWithoutChangingPublishCache(string basePath, string rootKind)
    {
        Assert.SkipWhen(rootKind == "linked" && OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var root = CreateSiteRoot("dev-images");
        var contentSite = rootKind == "local" ? root : CreateSiteRoot("dev-external-images");
        var directory = Path.Combine(contentSite, "content");
        if (rootKind == "linked")
        {
            var link = Path.Combine(root, "linked-content");
            Directory.CreateSymbolicLink(link, directory);
            directory = link;
        }
        await WritePostAsync(contentSite, "stable", "Image", "![image](source.png)");
        await WritePostAsync(contentSite, "changing", "Other image", "![image](source.png)");
        var source = Path.Combine(contentSite, "content", "source.png");
        WriteImage(SkiaSharp.SKColors.Red);
        var info = new SiteInfo { Name = "Images", BaseUrl = new Uri("https://example.com" + basePath) };
        var publishingBuilder = CreateBuilder(root, directory: directory);
        publishingBuilder.UseSiteInfo(info);
        await using (var publishing = publishingBuilder.BuildSite()) { await publishing.PublishAsync("dist"); }
        var before = SnapshotDirectory(Path.Combine(root, ".kiji", "cache"));
        var builder = CreateBuilder(root, directory: directory, serve: true);
        builder.UseSiteInfo(info);
        await using var app = builder.BuildSite();
        var (server, web) = await app.StartDevServerAsync(TestUrls.EphemeralPort, CancellationToken.None);
        await using (server)
        {
            using var client = new HttpClient { BaseAddress = new Uri(web.Urls.First()) };
            var first = ImageSource(await client.GetStringAsync(basePath + "md/stable/"));
            Assert.StartsWith(basePath + "_images/", first, StringComparison.Ordinal);
            Assert.Equal(first, ImageSource(await client.GetStringAsync(basePath + "md/changing/")));
            var original = await client.GetByteArrayAsync(first);
            using var socket = new System.Net.WebSockets.ClientWebSocket();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await socket.ConnectAsync(new UriBuilder(client.BaseAddress) { Scheme = "ws", Path = basePath + "_kiji/reload" }.Uri, timeout.Token);
            var reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
            async Task<string> ReloadedPageAsync(Func<System.Net.HttpStatusCode, string, bool> matches)
            {
                while (true)
                {
                    await reload;
                    using var response = await client.GetAsync(basePath + "md/stable/", timeout.Token);
                    var body = await response.Content.ReadAsStringAsync(timeout.Token);
                    if (matches(response.StatusCode, body)) { return body; }
                    reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
                }
            }
            WriteImage(SkiaSharp.SKColors.Blue);
            var updated = ImageSource(await ReloadedPageAsync((status, body) =>
                status == System.Net.HttpStatusCode.OK && ImageSource(body) != first));
            Assert.NotEqual(first, updated);
            Assert.Equal(updated, ImageSource(await client.GetStringAsync(basePath + "md/changing/")));
            var updatedBytes = await client.GetByteArrayAsync(updated);
            Assert.NotEqual(original, updatedBytes);

            reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
            File.Move(source, Path.Combine(contentSite, "content", "renamed.png"));
            await WritePostAsync(contentSite, "stable", "Image", "![image](renamed.png)");
            await WritePostAsync(contentSite, "changing", "Other image", "![image](renamed.png)");
            var renamed = ImageSource(await ReloadedPageAsync((status, body) =>
                status == System.Net.HttpStatusCode.OK && ImageSource(body) != updated));
            Assert.NotEqual(updated, renamed);
            Assert.Equal(renamed, ImageSource(await client.GetStringAsync(basePath + "md/changing/")));
            Assert.Equal(updatedBytes, await client.GetByteArrayAsync(renamed));
            if (rootKind == "linked")
            {
                var replacement = CreateSiteRoot("retargeted-content");
                await WritePostAsync(replacement, "stable", "Retargeted", "Retargeted body.\n\n![image](source.png)");
                File.Copy(Path.Combine(contentSite, "content", "renamed.png"), Path.Combine(replacement, "content", "source.png"));
                reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
                Directory.Delete(directory);
                Directory.CreateSymbolicLink(directory, Path.Combine(replacement, "content"));
                await ReloadedPageAsync((status, body) => status == System.Net.HttpStatusCode.OK && body.Contains("Retargeted body.", StringComparison.Ordinal));
                reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
                await WritePostAsync(replacement, "stable", "Retargeted edit", "Retargeted edit body.\n\n![image](source.png)");
                await ReloadedPageAsync((status, body) => status == System.Net.HttpStatusCode.OK && body.Contains("Retargeted edit body.", StringComparison.Ordinal));
                reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
                var oldTarget = Path.Combine(replacement, "old-content");
                Directory.Move(Path.Combine(replacement, "content"), oldTarget);
                var missing = await ReloadedPageAsync((status, _) => status == System.Net.HttpStatusCode.InternalServerError);
                Assert.Contains("Contents directory not found", missing, StringComparison.Ordinal);
                reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
                Directory.CreateDirectory(Path.Combine(replacement, "content"));
                File.Copy(Path.Combine(oldTarget, "source.png"), Path.Combine(replacement, "content", "source.png"));
                await WritePostAsync(replacement, "stable", "Replaced target", "Replaced target body.\n\n![image](source.png)");
                await ReloadedPageAsync((status, body) => status == System.Net.HttpStatusCode.OK && body.Contains("Replaced target body.", StringComparison.Ordinal));
                reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
                await WritePostAsync(replacement, "stable", "Replaced target edit", "Replaced target edit body.\n\n![image](source.png)");
                await ReloadedPageAsync((status, body) => status == System.Net.HttpStatusCode.OK && body.Contains("Replaced target edit body.", StringComparison.Ordinal));
            }
            await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, null, timeout.Token);
            await web.StopAsync();
        }
        var after = SnapshotDirectory(Path.Combine(root, ".kiji", "cache"));
        Assert.Equal(before.Keys.Order(), after.Keys.Order());
        foreach (var (path, entry) in before)
        {
            Assert.Equal(entry.Bytes, after[path].Bytes);
            Assert.Equal(entry.LastWriteTimeUtc, after[path].LastWriteTimeUtc);
        }

        void WriteImage(SkiaSharp.SKColor color)
        {
            using var bitmap = new SkiaSharp.SKBitmap(32, 32);
            bitmap.Erase(color);
            using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(source, encoded.ToArray());
        }
    }

    [Fact]
    public async Task CacheOnly_RepairsImagesWithoutRenderingHtml()
    {
        var root = CreateSiteRoot("images");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1, 2, 3]);
        await using var processor = new TrackingImageProcessor();
        var renders = 0;
        void Record() { Interlocked.Increment(ref renders); }
        async Task Build()
        {
            var builder = CreateBuilder(root, Record);
            builder.Services.AddSingleton<IImageProcessor>(processor);
            await using var app = builder.BuildSite();
            await app.PublishAsync("dist");
        }
        await Build();
        var count = renders;
        var manifest = await ReadCacheManifest(root);
        var output = Assert.Single(manifest.Pages.SelectMany(p => p.AdditionalOutputs));
        await File.WriteAllTextAsync(Path.Combine(root, ".kiji", "cache", "images", output.Hash), "broken");
        Directory.Delete(Path.Combine(root, "dist"), recursive: true);
        await Build();
        Assert.Equal(count, renders);
        Assert.Equal(2, processor.Calls);
        Assert.Equal(output.Hash, BuildFingerprint.HashFile(Path.Combine(root, "dist", output.RelativePath)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OwnedImages_UseStampsAndRestoreVerifiedCache(bool preserveStamp)
    {
        var root = CreateSiteRoot("image-stamps");
        await WritePostAsync(root, "stable", "Image", "![image](source.png)");
        await File.WriteAllBytesAsync(Path.Combine(root, "content", "source.png"), [1, 2, 3]);
        await using var processor = new TrackingImageProcessor();
        async Task Build()
        {
            var builder = CreateBuilder(root);
            builder.Services.AddSingleton<IImageProcessor>(processor);
            await using var app = builder.BuildSite();
            await app.PublishAsync("dist");
        }
        await Build();
        var output = Assert.Single((await ReadCacheManifest(root)).Pages.SelectMany(page => page.AdditionalOutputs));
        var path = Path.Combine(root, "dist", output.RelativePath);
        var original = File.ReadAllBytes(path);
        var changed = original.ToArray();
        changed[0] ^= 1;
        File.WriteAllBytes(path, changed);
        File.SetLastWriteTimeUtc(path, preserveStamp ? output.Stamp!.Value.LastWriteTimeUtc : output.Stamp!.Value.LastWriteTimeUtc.AddMinutes(-1));
        await Build();
        Assert.Equal(preserveStamp ? changed : original, File.ReadAllBytes(path));
        File.Delete(path);
        await Build();
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(1, processor.Calls);
    }

    [Fact]
    public async Task ConcurrentPublish_SerializesCacheTransactions()
    {
        var root = CreateSiteRoot("parallel");
        await Task.WhenAll(BuildAsync(root), BuildAsync(root));
        Assert.True((await ReadCacheManifest(root)).IsValid());
        var scratch = CreateSiteRoot("parallel-scratch");
        await BuildAsync(scratch);
        AssertDirectoriesIdentical(Path.Combine(scratch, "dist"), Path.Combine(root, "dist"));
    }

    [Fact]
    public async Task NewOutputDirectory_RecordsTheStampsAListingReports()
    {
        var root = CreateSiteRoot("new-output");
        var output = Path.Combine(root, "dist");
        Assert.False(Directory.Exists(output));
        await BuildAsync(root);

        var manifest = await ReadCacheManifest(root);
        Assert.NotEmpty(manifest.Pages);
        foreach (var page in manifest.Pages)
        {
            Assert.Equal(OutputStamp.Read(Path.Combine(output, page.OutputRelativePath)), page.Stamp);
            foreach (var additional in page.AdditionalOutputs)
            {
                Assert.Equal(OutputStamp.Read(Path.Combine(output, additional.RelativePath)), additional.Stamp);
            }
        }
        var scratch = CreateSiteRoot("new-output-listed");
        Directory.CreateDirectory(Path.Combine(scratch, "dist"));
        await BuildAsync(scratch);
        AssertDirectoriesIdentical(Path.Combine(scratch, "dist"), output);
    }

    private static async Task<BuildManifest> ReadCacheManifest(string root)
    {
        var cache = Path.Combine(root, ".kiji", "cache");
        var manifest = System.Text.Json.JsonSerializer.Deserialize(await File.ReadAllBytesAsync(Path.Combine(cache, "manifest.json")),
            BuildManifestJsonContext.Default.BuildManifest)!;
        var bytes = await File.ReadAllBytesAsync(Path.Combine(cache, manifest.HtmlFile));
        foreach (var page in manifest.Pages) { page.Html = bytes.AsMemory(page.HtmlOffset, page.HtmlLength); }
        return manifest;
    }

    private static void CopyTree(string source, string destination)
    {
        foreach (var directory in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
        {
            Directory.CreateDirectory(Path.Combine(destination, Path.GetRelativePath(source, directory)));
        }
        foreach (var path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(destination, Path.GetRelativePath(source, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, overwrite: true);
        }
    }

    private string CreateSiteRoot(string name)
    {
        var root = Path.Combine(_testDir, name);
        Directory.CreateDirectory(Path.Combine(root, "content"));
        Directory.CreateDirectory(Path.Combine(root, "static"));

        File.WriteAllText(Path.Combine(root, "static", "app.css"), "body { margin: 0; }");
        WritePostAsync(root, "stable", "Stable Post", "Stable body.").GetAwaiter().GetResult();
        WritePostAsync(root, "changing", "Changing Post", "Original body.").GetAwaiter().GetResult();
        return root;
    }

    private static async Task WritePostAsync(string root, string slug, string title, string body)
    {
        await File.WriteAllTextAsync(
            Path.Combine(root, "content", $"{slug}.md"),
            $"""
            ---
            title: {title}
            createdAt: 2026-03-18
            ---

            {body}
            """);
    }

    private static async Task BuildAsync(string root, Action? onRender = null, string? derivedOutputs = null)
    {
        await using var app = CreateBuilder(root, onRender, derivedOutputs: derivedOutputs).BuildSite();
        await app.PublishAsync(Path.Combine(root, "dist"));
    }

    private static HostApplicationBuilder CreateBuilder(string root, Action? onRender = null, string directory = "content", bool serve = false,
        string? derivedOutputs = null)
    {
        var metadata = SiteRuntimeMetadata.Read(name => name switch
        {
            "Kiji.OutputPath" => serve ? null : "dist",
            "Kiji.DerivedOutputsPath" => derivedOutputs,
            _ => null,
        });
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")), metadata);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(builder.GetSitePaths().ProjectDirectory, "static"));

        builder.Services.Configure<MarkdownOptions>(options => options.Pipeline.DocumentProcessed += _ => onRender?.Invoke());
        builder.AddMarkdownContent<FrontMatter>(options => options.Directory = directory);
        builder.RegisterContent<Post>(static _ => []);
        TestArticleContents.MapSite(builder);
        builder.AddPageParameters<MarkdownPostTestPage>(static services => services
            .GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>()
            .Select(static post => new { Slug = Path.GetFileNameWithoutExtension(post.Id), ContentKey = post.Id }));

        return builder;
    }

    private static string ImageSource(string html) =>
        System.Text.RegularExpressions.Regex.Match(html, "src=\"([^\"]+)\"").Groups[1].Value;

    private static Dictionary<string, (byte[] Bytes, DateTime LastWriteTimeUtc)> SnapshotDirectory(string directory)
    {
        return Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories).ToDictionary(
            file => Path.GetRelativePath(directory, file),
            file => (File.ReadAllBytes(file), File.GetLastWriteTimeUtc(file)),
            StringComparer.OrdinalIgnoreCase);
    }

    private static void AssertDirectoriesIdentical(string expectedDir, string actualDir)
    {
        var expected = SnapshotDirectory(expectedDir);
        var actual = SnapshotDirectory(actualDir);

        Assert.Equal(
            expected.Keys.Order(StringComparer.OrdinalIgnoreCase),
            actual.Keys.Order(StringComparer.OrdinalIgnoreCase));

        foreach (var (path, (bytes, _)) in expected)
        {
            Assert.True(bytes.AsSpan().SequenceEqual(actual[path].Bytes), $"Output file '{path}' differs from the from-scratch build.");
        }
    }
}

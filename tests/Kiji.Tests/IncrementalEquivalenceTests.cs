using System.Globalization;
using System.Text;
using Kiji.Markdown;
using Kiji.Paths;
using Kiji.Sitemaps;
using Kiji.Tests.TestSite;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Tests;

public sealed class IncrementalEquivalenceTests : IDisposable
{
    private const int Steps = 10;
    private static readonly string[] Slugs = ["alpha", "beta", "gamma", "delta", "epsilon"];
    private static readonly string[] Images = ["red", "green"];
    private static readonly string[] Words = ["kiji", "razor", "static", "page", "cache", "build", "html", "markdown"];
    private static readonly Uri[] BaseUrls = [new("https://example.com/"), new("https://example.org/")];

    private readonly string _testDir = Path.Combine(Path.GetTempPath(), $"IncrementalEquivalenceTests_{Guid.NewGuid():N}");

    public static TheoryData<int> Seeds => [.. Enumerable.Range(1, 16)];

    public void Dispose()
    {
        if (Directory.Exists(_testDir))
        {
            Directory.Delete(_testDir, recursive: true);
        }
    }

    [Theory]
    [MemberData(nameof(Seeds))]
    public async Task IncrementalBuild_AfterAnyEditSequence_MatchesFromScratchBuild(int seed)
    {
        var site = new EditableSite(Path.Combine(_testDir, "incremental"), new Random(seed));
        var edits = new List<string>();
        await BuildAsync(site.Root, site.BaseUrl);

        for (var step = 1; step <= Steps; step++)
        {
            edits.Add(site.ApplyRandomEdit());
            await BuildAsync(site.Root, site.BaseUrl);

            var scratch = Path.Combine(_testDir, $"scratch-{step}");
            site.CopySourcesTo(scratch);
            await BuildAsync(scratch, site.BaseUrl);
            var difference = FirstDifference(Path.Combine(scratch, "dist"), Path.Combine(site.Root, "dist"));
            Assert.True(difference is null,
                $"Seed {seed}, step {step}: the incremental output differs from a from-scratch build at {difference}. Edits so far:"
                + Environment.NewLine + string.Join(Environment.NewLine, edits));
            Directory.Delete(scratch, recursive: true);
        }
    }

    [Fact]
    public async Task IncrementalBuild_SameRouteAndParametersWithDifferentComponent_MatchesFromScratchBuild()
    {
        var initial = await PublishAsync("incremental", archive: false);
        var incremental = await PublishAsync("incremental", archive: true);
        var clean = await PublishAsync("clean", archive: true);

        Assert.Contains(nameof(Primary), initial, StringComparison.Ordinal);
        Assert.Contains(nameof(Archive), clean, StringComparison.Ordinal);
        Assert.Equal(clean, incremental);

        async Task<string> PublishAsync(string directory, bool archive)
        {
            var root = Path.Combine(_testDir, directory);
            var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root));
            builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
            builder.AddPageParameters<Primary>(_ => archive ? [] : [new { Slug = "news" }]);
            builder.AddPageParameters<Archive>(_ => archive ? [new { Slug = "news" }] : []);
            await using var site = builder.BuildSite();
            await site.PublishAsync("dist");
            return await File.ReadAllTextAsync(Path.Combine(root, "dist", "news", "news", "index.html"));
        }
    }

    private abstract class NewsPage : ComponentBase
    {
        [Parameter] public string Slug { get; set; } = string.Empty;

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddContent(0, GetType().Name);
        }
    }

    [Route("/{Slug}/news")]
    private sealed class Primary : NewsPage;

    [Route("/news/{Slug}")]
    private sealed class Archive : NewsPage;

    [Fact]
    public async Task IncrementalBuild_AfterCaseOnlyRouteRename_KeepsOnlyTheCurrentPage()
    {
        var site = new EditableSite(Path.Combine(_testDir, "incremental"), new Random(1));
        await BuildAsync(site.Root, site.BaseUrl);
        var content = Path.Combine(site.Root, "content");
        File.Move(Path.Combine(content, "alpha.md"), Path.Combine(content, "renamed.md"));
        File.Move(Path.Combine(content, "renamed.md"), Path.Combine(content, "Alpha.md"));

        await BuildAsync(site.Root, site.BaseUrl);

        var pages = Path.Combine(site.Root, "dist", "md");
        Assert.True(File.Exists(Path.Combine(pages, "Alpha", "index.html")));
        Assert.Single(Directory.EnumerateDirectories(pages),
            path => string.Equals(Path.GetFileName(path), "Alpha", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CaseOnlyIdRename_MatchesCleanBuildOnUnchangedRoute(bool passItem)
    {
        var site = new EditableSite(Path.Combine(_testDir, "incremental"), new Random(1));
        await PublishAsync(site.Root);
        var content = Path.Combine(site.Root, "content");
        File.Move(Path.Combine(content, "alpha.md"), Path.Combine(content, "renamed.md"));
        File.Move(Path.Combine(content, "renamed.md"), Path.Combine(content, "Alpha.md"));

        var incremental = await PublishAsync(site.Root);
        var scratch = Path.Combine(_testDir, "scratch");
        site.CopySourcesTo(scratch);
        var clean = await PublishAsync(scratch);
        Assert.Contains("Alpha.md", clean, StringComparison.Ordinal);
        Assert.Equal(clean, incremental);

        async Task<string> PublishAsync(string root)
        {
            var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")));
            builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
            TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(root, "static"));
            builder.Services.AddSingleton(new ContentRenderLog());
            builder.AddMarkdownContent<FrontMatter>();
            builder.AddPageParameters<ItemLookupTestPage>(services =>
            {
                var posts = services.GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>();
                return [new { Slug = "fixed", ContentKey = "ALPHA.md", Post = passItem ? posts["ALPHA.md"] : null }];
            });
            await using var app = builder.BuildSite();
            await app.PublishAsync("dist");
            return await File.ReadAllTextAsync(Path.Combine(root, "dist", "lookup", "fixed", "index.html"));
        }
    }

    private static async Task BuildAsync(string root, Uri baseUrl)
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(root, Path.Combine(root, "obj", "site")));
        builder.UseSiteInfo(new SiteInfo { BaseUrl = baseUrl, Name = "Equivalence", Language = "en" });
        TestSiteAssets.Bind(builder.GetSitePaths(), Path.Combine(root, "static"));
        builder.AddMarkdownContent<FrontMatter>();
        builder.RegisterContent<Post>(static _ => []);
        TestArticleContents.MapSite(builder);
        builder.AddPageParameters<MarkdownPostTestPage>(static services => Posts(services));
        builder.AddPageParameters<RelatedPostsTestPage>(static services => Posts(services));
        builder.AddSitemap();

        await using var app = builder.BuildSite();
        await app.PublishAsync(Path.Combine(root, "dist"));
    }

    private static IEnumerable<object> Posts(IServiceProvider services) => services
        .GetRequiredService<ContentCollection<MarkdownContent<FrontMatter>>>()
        .Select(static post => new { Slug = Path.GetFileNameWithoutExtension(post.Id), ContentKey = post.Id });

    private static string? FirstDifference(string expectedDirectory, string actualDirectory)
    {
        var expected = Files(expectedDirectory);
        var actual = Files(actualDirectory);
        var missing = expected.Except(actual, StringComparer.Ordinal).FirstOrDefault();
        if (missing is not null)
        {
            return $"{missing} (missing)";
        }

        var extra = actual.Except(expected, StringComparer.Ordinal).FirstOrDefault();
        if (extra is not null)
        {
            return $"{extra} (not produced by a from-scratch build)";
        }

        return expected.FirstOrDefault(path => !File.ReadAllBytes(Path.Combine(expectedDirectory, path))
            .AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(actualDirectory, path))));
    }

    private static string[] Files(string directory) =>
        [.. Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(directory, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

    private sealed class EditableSite
    {
        private readonly Random _random;
        private readonly Dictionary<string, (string Title, string Body)> _posts = new(StringComparer.Ordinal);
        private readonly HashSet<string> _extraStaticFiles = new(StringComparer.Ordinal);
        private int _revision;

        public EditableSite(string root, Random random)
        {
            Root = root;
            _random = random;
            BaseUrl = BaseUrls[0];
            Directory.CreateDirectory(Path.Combine(root, "content", "images"));
            Directory.CreateDirectory(Path.Combine(root, "static"));
            File.WriteAllText(Path.Combine(root, "static", "app.css"), "body { margin: 0; }");
            foreach (var image in Images)
            {
                WriteImage(image);
            }

            foreach (var slug in Slugs.Take(3))
            {
                _posts[slug] = (Capitalize(slug), Body());
                WritePost(slug);
            }
        }

        public string Root { get; }

        public Uri BaseUrl { get; private set; }

        private string Dist => Path.Combine(Root, "dist");

        public string ApplyRandomEdit()
        {
            _revision++;
            return _random.Next(16) switch
            {
                0 => AddPost(),
                1 => EditBody(),
                2 => Retitle(),
                3 => DeletePost(),
                4 => SameLengthEditKeepingTimestamp(),
                5 => RewriteUnchanged(),
                6 => ReferenceImage(),
                7 => RepaintImage(),
                8 => EditStylesheet(),
                9 => AddOrRemoveStaticFile(),
                10 => SwitchBaseUrl(),
                11 => DeleteOutputFile(),
                12 => DamageOutputFile(),
                13 => AddStrayOutputFile(),
                14 => ReshapeStaticFile(),
                _ => DeleteManifest(),
            };
        }

        public void CopySourcesTo(string destination)
        {
            foreach (var directory in new[] { "content", "static" })
            {
                foreach (var path in Directory.EnumerateFiles(Path.Combine(Root, directory), "*", SearchOption.AllDirectories))
                {
                    var target = Path.Combine(destination, Path.GetRelativePath(Root, path));
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Copy(path, target);
                }
            }
        }

        private string AddPost()
        {
            var slug = Slugs.FirstOrDefault(slug => !_posts.ContainsKey(slug));
            if (slug is null)
            {
                return EditBody();
            }

            _posts[slug] = (Capitalize(slug), Body());
            WritePost(slug);
            return $"add post {slug}";
        }

        private string EditBody()
        {
            var slug = PickPost();
            _posts[slug] = (_posts[slug].Title, Body());
            WritePost(slug);
            return $"edit the body of {slug}";
        }

        private string Retitle()
        {
            var slug = PickPost();
            _posts[slug] = ($"{Capitalize(slug)} {_revision}", _posts[slug].Body);
            WritePost(slug);
            return $"retitle {slug}";
        }

        private string DeletePost()
        {
            if (_posts.Count == 1)
            {
                return AddPost();
            }

            var slug = PickPost();
            _posts.Remove(slug);
            File.Delete(PostPath(slug));
            return $"delete post {slug}";
        }

        private string SameLengthEditKeepingTimestamp()
        {
            var slug = PickPost();
            var path = PostPath(slug);
            var timestamp = File.GetLastWriteTimeUtc(path);
            var body = _posts[slug].Body;
            var index = body.IndexOf('a', StringComparison.Ordinal);
            var changed = index >= 0 ? string.Concat(body.AsSpan(0, index), "e", body.AsSpan(index + 1)) : body.Replace('e', 'a');
            _posts[slug] = (_posts[slug].Title, changed);
            WritePost(slug);
            File.SetLastWriteTimeUtc(path, timestamp);
            return $"change one letter of {slug} keeping its size and timestamp";
        }

        private string RewriteUnchanged()
        {
            var slug = PickPost();
            WritePost(slug);
            File.SetLastWriteTimeUtc(PostPath(slug), DateTime.UtcNow.AddMinutes(_revision));
            return $"rewrite {slug} with the same bytes and a new timestamp";
        }

        private string ReferenceImage()
        {
            var slug = PickPost();
            var image = Images[_random.Next(Images.Length)];
            _posts[slug] = (_posts[slug].Title, $"{Sentence()}{Environment.NewLine}{Environment.NewLine}![{image}](images/{image}.png)");
            WritePost(slug);
            return $"reference image {image} from {slug}";
        }

        private string RepaintImage()
        {
            var image = Images[_random.Next(Images.Length)];
            WriteImage(image);
            return $"repaint image {image}";
        }

        private string EditStylesheet()
        {
            File.WriteAllText(Path.Combine(Root, "static", "app.css"), $"body {{ margin: {_revision}px; }}");
            return "edit static/app.css";
        }

        private string AddOrRemoveStaticFile()
        {
            var name = $"extra-{_random.Next(2)}.txt";
            var path = Path.Combine(Root, "static", name);
            if (_extraStaticFiles.Remove(name))
            {
                File.Delete(path);
                return $"delete static/{name}";
            }

            _extraStaticFiles.Add(name);
            File.WriteAllText(path, $"revision {_revision}");
            return $"add static/{name}";
        }

        private string ReshapeStaticFile()
        {
            var file = Path.Combine(Root, "static", "archive");
            if (File.Exists(file))
            {
                File.Delete(file);
                File.WriteAllText(Path.Combine(Directory.CreateDirectory(file).FullName, "2026.txt"), $"revision {_revision}");
                return "replace static/archive with static/archive/2026.txt";
            }

            if (Directory.Exists(file)) { Directory.Delete(file, recursive: true); }
            File.WriteAllText(file, $"revision {_revision}");
            return "replace static/archive/2026.txt with static/archive";
        }

        private string SwitchBaseUrl()
        {
            BaseUrl = BaseUrl == BaseUrls[0] ? BaseUrls[1] : BaseUrls[0];
            return $"set BaseUrl to {BaseUrl}";
        }

        private string DeleteOutputFile()
        {
            var file = PickOutputFile();
            File.Delete(Path.Combine(Dist, file));
            return $"delete output {file}";
        }

        private string DamageOutputFile()
        {
            var file = PickOutputFile();
            File.AppendAllText(Path.Combine(Dist, file), "damage");
            return $"append to output {file}";
        }

        private string AddStrayOutputFile()
        {
            var path = Path.Combine(Dist, "stray", $"{_revision}.txt");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "not produced");
            return $"add stray output stray/{_revision}.txt";
        }

        private string DeleteManifest()
        {
            File.Delete(Path.Combine(Root, ".kiji", "cache", "manifest.json"));
            return "delete .kiji/cache/manifest.json";
        }

        private string PickPost()
        {
            var slugs = _posts.Keys.Order(StringComparer.Ordinal).ToArray();
            return slugs[_random.Next(slugs.Length)];
        }

        private string PickOutputFile()
        {
            var files = Files(Dist);
            return files[_random.Next(files.Length)];
        }

        private string PostPath(string slug) => Path.Combine(Root, "content", $"{slug}.md");

        private void WritePost(string slug)
        {
            var (title, body) = _posts[slug];
            File.WriteAllText(PostPath(slug), $"---\ntitle: {title}\ncreatedAt: 2026-03-18\n---\n\n{body}\n", Encoding.UTF8);
        }

        private void WriteImage(string name)
        {
            using var bitmap = new SkiaSharp.SKBitmap(64, 48);
            bitmap.Erase(new SkiaSharp.SKColor((byte)_random.Next(256), (byte)_random.Next(256), (byte)_random.Next(256)));
            using var encoded = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
            File.WriteAllBytes(Path.Combine(Root, "content", "images", $"{name}.png"), encoded.ToArray());
        }

        private string Body() =>
            _random.Next(2) == 0 ? Sentence() : $"{Sentence()}\n\n![image](images/{Images[_random.Next(Images.Length)]}.png)";

        private string Sentence() =>
            string.Join(' ', Enumerable.Range(0, 4 + _random.Next(6)).Select(_ => Words[_random.Next(Words.Length)]))
            + " " + _revision.ToString(CultureInfo.InvariantCulture) + ".";

        private static string Capitalize(string slug) => char.ToUpperInvariant(slug[0]) + slug[1..];
    }
}

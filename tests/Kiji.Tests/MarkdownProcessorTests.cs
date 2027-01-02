using System.Text.RegularExpressions;
using Kiji.Generation;
using Kiji.Images;
using Kiji.Images.Skia;
using Kiji.Incremental;
using Kiji.Markdown;
using Kiji.Paths;
using Kiji.Rendering;
using SkiaSharp;
using Xunit;

namespace Kiji.Tests;

public sealed class MarkdownProcessorTests : IDisposable
{
    private readonly string _testDir = Directory.CreateTempSubdirectory("kiji-markdown-processor-").FullName;
    private readonly string _testFilesDir;
    private readonly string _outputDir;
    private readonly string _cacheDir;

    public MarkdownProcessorTests()
    {
        _testFilesDir = Path.Combine(_testDir, "files");
        _outputDir = Path.Combine(_testDir, "output");
        _cacheDir = Path.Combine(_testDir, "cache");
        Directory.CreateDirectory(_testFilesDir);
        Directory.CreateDirectory(_outputDir);
    }

    public void Dispose() => Directory.Delete(_testDir, recursive: true);

    [Fact]
    public async Task SequentialDocuments_ResetFirstImageLoadingAndShareImageUrls()
    {
        var processor = CreateProcessor();
        TestImages.WritePng(Path.Combine(_testFilesDir, "a.png"), 32, 32, SKColors.Red);
        var firstHtml = await RenderAsync("first.md", "![First](a.png)\n\n![Second](a.png)", processor);
        var secondHtml = await RenderAsync("second.md", "![Next](a.png)", processor);
        Assert.Contains("loading=\"eager\"", firstHtml, StringComparison.Ordinal);
        Assert.Contains("loading=\"lazy\"", firstHtml, StringComparison.Ordinal);
        Assert.Contains("sizes=\"auto, ", firstHtml, StringComparison.Ordinal);
        Assert.Equal(ImageSource(firstHtml), ImageSource(secondHtml));
        Assert.StartsWith("/_images/", ImageSource(firstHtml), StringComparison.Ordinal);
        Assert.Contains("loading=\"eager\"", secondHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("loading=\"lazy\"", secondHtml, StringComparison.Ordinal);
        Assert.DoesNotContain("sizes=\"auto, ", secondHtml, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(_outputDir, "*.webp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ProcessAsync_ReferencedImage_MaterializedIntoSharedOutputWithRootRelativeUrl()
    {
        TestImages.WritePng(Path.Combine(_testFilesDir, "used.png"), 1200, 800, SKColors.Red);
        TestImages.WritePng(Path.Combine(_testFilesDir, "unused.png"), 800, 600, SKColors.Red);

        var htmlContent = await RenderAsync("with-image.md", "![Used](used.png)");

        var generatedFiles = Directory.GetFiles(Path.Combine(_outputDir, "_images"), "*.webp", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Cast<string>()
            .ToArray();

        Assert.StartsWith("/_images/", ImageSource(htmlContent), StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(_outputDir, "blog")));
        Assert.Contains(generatedFiles, static fileName => fileName.StartsWith("used.png.", StringComparison.Ordinal));
        Assert.DoesNotContain(generatedFiles, static fileName => fileName.StartsWith("unused.png.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ProcessAsync_EncodedImageWithQueryAndFragment_IsBundled()
    {
        TestImages.WritePng(Path.Combine(_testFilesDir, "my photo.png"), 100, 60, SKColors.Red);
        var html = await RenderAsync("encoded.md", "![Photo](my%20photo.png?v=1#preview)");
        Assert.StartsWith("/_images/", ImageSource(html), StringComparison.Ordinal);
        Assert.Contains("/my%20photo.png.", html, StringComparison.Ordinal);
        Assert.Contains("srcset=\"/_images/", html, StringComparison.Ordinal);
        Assert.NotEmpty(Directory.GetFiles(_outputDir, "my photo.png.*.webp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task ProcessAsync_MissingImage_ThrowsWithFileAndUrl()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RenderAsync("broken.md", "![Missing](missing.png)"));

        Assert.Contains("missing.png", exception.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(_testFilesDir, "broken.md"), exception.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(_testFilesDir, "missing.png"), exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/kiji/", false)]
    [InlineData("/kiji/", true)]
    [InlineData("/%E6%97%A5%E6%9C%AC/", false)]
    [InlineData("/%E6%97%A5%E6%9C%AC/", true)]
    public async Task SeparateArticleDirectories_ShareParentImageAndHonorBasePath(string basePath, bool tracked)
    {
        Directory.CreateDirectory(Path.Combine(_testFilesDir, "shared"));
        TestImages.WritePng(Path.Combine(_testFilesDir, "shared", "my photo.png"), 1200, 800, SKColors.Red);
        var processor = CreateProcessor(new SiteInfo { Name = "Images", BaseUrl = new Uri("https://example.com" + basePath) });
        var results = await Task.WhenAll(
            RenderAsync("a/index.md", "![Photo](../shared/my%20photo.png)", processor, tracked),
            RenderAsync("b/index.md", "![Photo](../shared/./my%20photo.png?version=1#preview)", processor, tracked));
        Assert.Equal(results[0], results[1]);
        Assert.StartsWith(basePath + "_images/", ImageSource(results[0]), StringComparison.Ordinal);
        var variants = Directory.GetFiles(_outputDir, "*.webp", SearchOption.AllDirectories);
        Assert.Equal(4, variants.Length);
        Assert.Equal(Path.Combine(_outputDir, "_images"), Assert.Single(variants.Select(Path.GetDirectoryName).Distinct()));
        Assert.All(variants, path => Assert.Contains(
            basePath + string.Join('/', Path.GetRelativePath(_outputDir, path).Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString)),
            results[0], StringComparison.Ordinal));
    }

    [Fact]
    public async Task SameNamedSources_CustomProcessorOutputsDoNotCollide()
    {
        Directory.CreateDirectory(Path.Combine(_testFilesDir, "a"));
        Directory.CreateDirectory(Path.Combine(_testFilesDir, "b"));
        await File.WriteAllBytesAsync(Path.Combine(_testFilesDir, "a", "photo.png"), [1]);
        await File.WriteAllBytesAsync(Path.Combine(_testFilesDir, "b", "photo.png"), [2]);
        var processor = CreateProcessor(imageProcessor: new TestSite.PageServices.VaryingImageProcessor());
        var results = await Task.WhenAll(
            RenderAsync("a/index.md", "![Photo](photo.png)", processor),
            RenderAsync("b/index.md", "![Photo](photo.png)", processor));
        Assert.NotEqual(ImageSource(results[0]), ImageSource(results[1]));
        Assert.Equal(2, Directory.GetFiles(_outputDir, "image.svg", SearchOption.AllDirectories).Length);
    }

    [Theory]
    [InlineData("../unwatched.png")]
    [InlineData("../../outside.png")]
    [InlineData("%5Csrv%5Cshared%5Clogo.png")]
    [InlineData(@"\srv\shared\logo.png")]
    [InlineData("%2Fetc%2Flogo.png")]
    public async Task ImagesOutsideWatchedProjectRoots_FailBeforePublishing(string url)
    {
        await File.WriteAllBytesAsync(Path.Combine(_testDir, "unwatched.png"), [1, 2, 3]);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RenderAsync("invalid.md", $"![Invalid]({url})"));
        Assert.Contains("invalid.md", exception.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_outputDir, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImageLinksCannotEscapeWatchedRoots(bool directoryLink)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var outside = Path.Combine(_testDir, "outside");
        Directory.CreateDirectory(outside);
        await File.WriteAllBytesAsync(Path.Combine(outside, "photo.png"), [1, 2, 3]);
        var link = Path.Combine(_testFilesDir, directoryLink ? "linked" : "linked.png");
        if (directoryLink) { Directory.CreateSymbolicLink(link, outside); }
        else { File.CreateSymbolicLink(link, Path.Combine(outside, "photo.png")); }
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RenderAsync("linked.md", $"![Link]({(directoryLink ? "linked/photo.png" : "linked.png")})"));
        Assert.Contains("symbolic links", exception.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(_outputDir, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreviouslyReadPaths_StillRejectReplacementWithSymbolicLinks(bool directoryLink)
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links requires privileges on Windows.");
        var shared = Path.Combine(_testFilesDir, "shared");
        var outside = Path.Combine(_testDir, "outside");
        Directory.CreateDirectory(shared);
        Directory.CreateDirectory(outside);
        var image = Path.Combine(shared, "photo.png");
        TestImages.WritePng(image, 32, 32, SKColors.Red);
        TestImages.WritePng(Path.Combine(outside, "photo.png"), 32, 32, SKColors.Red);
        var processor = CreateProcessor();
        await RenderAsync("cached.md", "![Photo](shared/photo.png)", processor);

        if (directoryLink)
        {
            Directory.Delete(shared, recursive: true);
            Directory.CreateSymbolicLink(shared, outside);
        }
        else
        {
            File.Delete(image);
            File.CreateSymbolicLink(image, Path.Combine(outside, "photo.png"));
        }

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RenderAsync("cached.md", "![Photo](shared/photo.png)", processor));
        Assert.Contains("symbolic links", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CaseAliasesOnInsensitiveFilesystems_ShareOneImageFamily()
    {
        TestImages.WritePng(Path.Combine(_testFilesDir, "Photo.png"), 32, 32, SKColors.Red);
        Assert.SkipUnless(File.Exists(Path.Combine(_testFilesDir, "photo.png")), "Requires a case-insensitive filesystem.");
        var html = await RenderAsync("cases.md", "![First](Photo.png)\n\n![Second](photo.png)");
        var urls = Regex.Matches(html, "src=\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToArray();
        Assert.Equal(2, urls.Length);
        Assert.Equal(urls[0], urls[1]);
        Assert.Single(Directory.GetFiles(_outputDir, "*.webp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task AddedImage_IsVisibleBeforeSnapshotInvalidation()
    {
        TestImages.WritePng(Path.Combine(_testFilesDir, "first.png"), 32, 32, SKColors.Red);
        var processor = CreateProcessor();
        await RenderAsync("first.md", "![First](first.png)", processor);
        TestImages.WritePng(Path.Combine(_testFilesDir, "added.png"), 32, 32, SKColors.Red);
        var html = await RenderAsync("second.md", "![Added](added.png)", processor);
        Assert.Contains("added.png.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CaseDistinctAddedImage_DoesNotResolveToPreviouslyReadLowercaseName()
    {
        TestImages.WritePng(Path.Combine(_testFilesDir, "photo.png"), 32, 32, SKColors.Red);
        Assert.SkipWhen(File.Exists(Path.Combine(_testFilesDir, "Photo.png")), "Requires a case-sensitive filesystem.");
        var processor = CreateProcessor();
        var first = await RenderAsync("first.md", "![First](photo.png)", processor);
        TestImages.WritePng(Path.Combine(_testFilesDir, "Photo.png"), 64, 64, SKColors.Red);
        var second = await RenderAsync("second.md", "![Second](Photo.png)", processor);
        Assert.NotEqual(ImageSource(first), ImageSource(second));
        Assert.Contains("width=\"64\"", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InvalidImagePath_ReportsMarkdownAndReference()
    {
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RenderAsync("invalid-path.md", "![Invalid](a%00.png)"));
        Assert.Contains("a%00.png", exception.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(_testFilesDir, "invalid-path.md"), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DamagedImage_ReportsMarkdownAndReference()
    {
        var path = Path.Combine(_testFilesDir, "broken.png");
        TestImages.WritePng(path, 320, 240, SKColors.Red);
        await File.WriteAllBytesAsync(path, File.ReadAllBytes(path)[..^40]);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => RenderAsync("damaged.md", "![Damaged](./broken.png)"));
        Assert.Contains("'./broken.png'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine(_testFilesDir, "damaged.md"), exception.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidDataException>(exception.InnerException);
    }

    [Fact]
    public async Task UnpairedSurrogateName_CanBeRenderedOnWindows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "NTFS supports unpaired UTF-16 surrogates.");
        var name = "photo\uD800.png";
        TestImages.WritePng(Path.Combine(_testFilesDir, name), 32, 32, SKColors.Red);
        var html = await RenderAsync("surrogate.md", $"![Photo]({name.ToUpperInvariant()})");
        Assert.Contains("photo%25d800.png.", html, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(_outputDir, "*.webp", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task UnicodeNormalizationAlias_CanResolveAnExistingImage()
    {
        var diskName = "cafe\u0301.png";
        var alias = "caf\u00e9.png";
        TestImages.WritePng(Path.Combine(_testFilesDir, diskName), 32, 32, SKColors.Red);
        Assert.SkipUnless(File.Exists(Path.Combine(_testFilesDir, alias)), "Requires a normalization-insensitive filesystem.");
        var html = await RenderAsync("unicode.md", $"![Photo]({alias})");
        Assert.Contains("caf%C3%A9.png.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShortFilenameAlias_CanResolveAnExistingImage()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "8.3 aliases require Windows.");
        var path = Path.Combine(_testFilesDir, "Photograph with a long name.png");
        TestImages.WritePng(path, 32, 32, SKColors.Red);
        using var command = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/d /c for %I in (\"{path}\") do @echo %~sI",
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        var shortPath = (await command.StandardOutput.ReadToEndAsync()).Trim();
        await command.WaitForExitAsync();
        var shortName = Path.GetFileName(shortPath);
        Assert.SkipUnless(shortName.Contains('~') && File.Exists(shortPath), "8.3 names are disabled on this volume.");
        var html = await RenderAsync("short.md", $"![Photo]({shortName})");
        Assert.StartsWith("/_images/", ImageSource(html), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ColonInRelativeSourceName_IsSupportedOnUnix()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Colons are not ordinary Windows filename characters.");
        TestImages.WritePng(Path.Combine(_testFilesDir, "photo:one.png"), 32, 32, SKColors.Red);
        var html = await RenderAsync("colon.md", "![Photo](./photo:one.png)");
        Assert.Contains("photo%253Aone.png.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ProcessAsync_ImageWithoutPageRenderContext_Throws()
    {
        TestImages.WritePng(Path.Combine(_testFilesDir, "used.png"), 320, 240, SKColors.Red);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateProcessor().ProcessBodyAsync(Path.Combine(_testFilesDir, "no-context.md"), "![Used](used.png)"));

        Assert.Contains("page render", exception.Message, StringComparison.Ordinal);
    }

    private MarkdownProcessor CreateProcessor(SiteInfo? site = null, IImageProcessor? imageProcessor = null)
    {
        return new MarkdownProcessor(new ResolvedSitePaths
        {
            OutputDirectory = _outputDir,
            ImageCacheDirectory = _cacheDir,
            ImageWorkDirectory = Path.Combine(_testDir, "work"),
        }, site ?? TestArticleContents.CreateSiteInfo(), new ContentPath([_testFilesDir]), imageProcessor ?? new ImageProcessor(), new MarkdownOptions());
    }

    private async Task<string> RenderAsync(string fileName, string body, MarkdownProcessor? processor = null, bool tracked = false)
    {
        PageRenderContext.SetCurrent(new PageRenderContext
        {
            RoutePath = "/post/",
            Dependencies = tracked ? new BuildDependencyRecorder() : null,
        });
        try
        {
            return await (processor ?? CreateProcessor()).ProcessBodyAsync(Path.Combine(_testFilesDir, fileName), body);
        }
        finally
        {
            PageRenderContext.SetCurrent(null);
        }
    }

    private static string ImageSource(string html) => Regex.Match(html, "src=\"([^\"]+)\"").Groups[1].Value;
}

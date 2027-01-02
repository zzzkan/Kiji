using System.Collections.Immutable;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.WebSockets;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Kiji.PackageTests;

public sealed class PackageScenarios(PackageFixture fixture) : IClassFixture<PackageFixture>
{
    [Fact]
    public Task Publish_ToRazorSourceDirectory_PreservesSources() => fixture.ScenarioAsync(async () =>
    {
        fixture.Write("Site/Pages/About.razor", "@page \"/about\"\n<h1>About</h1>");
        var pages = Path.Combine(fixture.Site, "Pages");
        var source = Path.Combine(pages, "About.razor");
        var original = File.ReadAllBytes(source);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.DotnetAsync("publish", "Site/PackageSite.csproj", "-o", pages));

        Assert.Contains("empty output directory", error.Message, StringComparison.Ordinal);
        Assert.Equal(original, File.ReadAllBytes(source));
        Assert.False(File.Exists(Path.Combine(pages, "index.html")));
    });

    [Fact]
    public Task Publish_UsesSdkDefaultDestination() => fixture.ScenarioAsync(async () =>
    {
        const string project = "Site/PackageSite.csproj";
        var portable = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.DotnetAsync("build", project, "-c", "Release", "-p:UseCurrentRuntimeIdentifier=false"));
        Assert.Contains("KIJI1007", portable.Message, StringComparison.Ordinal);
        var disabledAssets = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.DotnetAsync("build", project, "-c", "Release", "-p:StaticWebAssetsEnabled=false"));
        Assert.Contains("KIJI1003", disabledAssets.Message, StringComparison.Ordinal);
        fixture.Replace(project, "\"Microsoft.NET.Sdk.Razor\"", "\"Microsoft.NET.Sdk\"");
        var plainSdk = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.DotnetAsync("build", project, "-c", "Release"));
        Assert.Contains("KIJI1003", plainSdk.Message, StringComparison.Ordinal);
        fixture.Replace(project, "\"Microsoft.NET.Sdk\"", "\"Microsoft.NET.Sdk.Razor\"");

        fixture.Write("Site/dist/previous.json", "{}");
        fixture.Write("Site/Runtime.razor", """
            @page "/runtime/"
            TieredPGO: @AppContext.GetData("System.Runtime.TieredPGO")
            """);
        await fixture.DotnetAsync("publish", project, "-c", "Release");
        var (runtimeIdentifier, runtimePackage, images) = await fixture.ResolveRuntimePackageAsync(project);
        var buildDirectory = Path.Combine(fixture.Site, "bin", "Release", fixture.ConsumerFramework, runtimeIdentifier);
        Assert.True(File.Exists(Path.Combine(buildDirectory, "publish", "index.html")));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(buildDirectory, "publish"), "*.webp", SearchOption.AllDirectories));
        if (runtimePackage == $"Kiji.Runtime.{runtimeIdentifier}")
        {
            Assert.DoesNotContain(RestoredLibraries("Site"), library => library.StartsWith("SkiaSharp", StringComparison.Ordinal));
        }
        Assert.False(File.Exists(Path.Combine(buildDirectory, "dist", "previous.json")));
        Assert.False(File.Exists(Path.Combine(fixture.Site, "dist", "index.html")));
        Assert.False(File.Exists(Path.Combine(buildDirectory, "PackageSite.pdb")));
        Assert.Contains("TieredPGO: False", File.ReadAllText(Path.Combine(buildDirectory, "publish", "runtime", "index.html")), StringComparison.OrdinalIgnoreCase);
        Assert.All(fixture.LibraryAssemblyFiles, library => Assert.Equal(fixture.PackageVersion,
            FileVersionInfo.GetVersionInfo(Path.Combine(buildDirectory, Path.GetFileName(library))).ProductVersion?.Split('+')[0]));

        if (images is not null)
        {
            foreach (var library in fixture.LibraryAssemblyFiles)
            {
                var fileName = Path.GetFileName(library);
                var image = Assert.Single(Directory.GetFiles(Path.Combine(images, "Kiji"), fileName, SearchOption.AllDirectories));
                Assert.Equal(File.ReadAllBytes(image), File.ReadAllBytes(Path.Combine(buildDirectory, fileName)));
            }
            foreach (var name in (string[])["Markdig", "YamlDotNet"])
            {
                var image = Assert.Single(Directory.GetFiles(Path.Combine(images, name), name + ".dll", SearchOption.AllDirectories));
                Assert.Equal(File.ReadAllBytes(image), File.ReadAllBytes(Path.Combine(buildDirectory, name + ".dll")));
            }
            Assert.DoesNotContain("kiji-r2r", File.ReadAllText(Path.Combine(buildDirectory, "PackageSite.deps.json")), StringComparison.Ordinal);
        }
    });

    [Fact]
    public Task Publish_RejectsServiceWorkerCollisionsBeforeWritingSiteFiles() => fixture.ScenarioAsync(async () =>
    {
        fixture.Replace("Site/Program.cs", "await builder.Build()", """
            builder.AddArtifact("extra.txt", (_, _, _) => Task.CompletedTask);
            await builder.Build()
            """);

        fixture.Write("Site/wwwroot/public.txt", "published asset");
        foreach (var (path, owner) in new[]
        {
            ("index.html", "generated page"),
            ("public.txt", "static file"),
            ("extra.txt", "artifact"),
        })
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                fixture.PublishAsync($"-p:ServiceWorkerAssetsManifest={path}"));
            Assert.Contains("ServiceWorkerAssetsManifest", failure.Message, StringComparison.Ordinal);
            Assert.Contains(owner, failure.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(path, failure.Message, StringComparison.Ordinal);
            Assert.False(File.Exists(Path.Combine(fixture.Site, "dist", "index.html")));
        }

        fixture.Replace("Site/PackageSite.csproj", "wwwroot/service-worker.js", "wwwroot/index.html");
        fixture.Write("Site/wwwroot/index.html", "development worker");
        var workerFailure = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PublishAsync());
        Assert.Contains("ServiceWorker script", workerFailure.Message, StringComparison.Ordinal);
        Assert.Contains("generated page", workerFailure.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(fixture.Site, "dist", "index.html")));
    });

    [Fact]
    public Task Publish_ShowingOnlyErrorsAndWarnings_ExplainsFailuresAndCaughtExceptions() => fixture.ScenarioAsync(async () =>
    {
        string[] onlyErrorsAndWarnings = ["-v", "q", "--tl:off"];
        fixture.Write("Site/BoundaryPage.razor", """
            @page "/boundary/"
            <ErrorBoundary><Failing Message="caught-exception" /></ErrorBoundary>
            """);
        fixture.Write("Site/Failing.razor", """
            @code {
                [Parameter] public string Message { get; set; } = "";
                protected override void OnInitialized() => throw new InvalidOperationException(Message, new FormatException("inner-reason"));
            }
            """);

        var caught = await fixture.PublishAsync([.. onlyErrorsAndWarnings, "-warnaserror"]);
        Assert.Contains("warning KIJI1010", caught, StringComparison.Ordinal);
        Assert.Contains("/boundary/: System.InvalidOperationException: caught-exception", caught, StringComparison.Ordinal);
        Assert.Contains("System.FormatException: inner-reason", caught, StringComparison.Ordinal);

        fixture.Write("Site/FailingPage.razor", """
            @page "/failing/"
            <Failing Message="@Reason" />
            @code { private const string Reason = "100%41 $(OS) @(Compile);'C:\\site\\a.md'\nsecond-line"; }
            """);
        var failed = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PublishAsync(onlyErrorsAndWarnings));
        Assert.Contains("error KIJI1009", failed.Message, StringComparison.Ordinal);
        Assert.Contains("System.InvalidOperationException: Page '/failing/' ('PackageSite.FailingPage') cannot be rendered.", failed.Message, StringComparison.Ordinal);
        Assert.Contains(@"System.InvalidOperationException: 100%41 $(OS) @(Compile);'C:\site\a.md'", failed.Message, StringComparison.Ordinal);
        Assert.Contains("second-line", failed.Message, StringComparison.Ordinal);
        Assert.Contains("System.FormatException: inner-reason", failed.Message, StringComparison.Ordinal);

        fixture.Replace("Site/Program.cs", "var builder = StaticSite", """
            if (args.Length == 0) { throw new InvalidOperationException("before-kiji"); }
            var builder = StaticSite
            """);
        var failedBeforeKiji = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PublishAsync(onlyErrorsAndWarnings));
        Assert.Matches("error KIJI1009: .*-v d", failedBeforeKiji.Message);
        Assert.DoesNotContain("second-line", failedBeforeKiji.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("KIJI1010", failedBeforeKiji.Message, StringComparison.Ordinal);
    });

    [Fact]
    public Task Publish_SiteThatDoesNotCompleteAPublish_Fails() => fixture.ScenarioAsync(async () =>
    {
        const string run = "await builder.Build().RunAsync();";
        var program = File.ReadAllText(Path.Combine(fixture.Site, "Program.cs"));
        var index = Path.Combine(fixture.Site, "dist", "index.html");
        await fixture.PublishAsync();
        Assert.Contains("Generated 0 pages", await fixture.PublishAsync(), StringComparison.Ordinal);

        await AssertNotPublishedAsync("""
            builder.Build();
            foreach (var cleaned in Directory.GetDirectories("obj", "kiji", SearchOption.AllDirectories)) { Directory.Delete(cleaned, recursive: true); }
            """);
        await AssertNotPublishedAsync($$"""
            builder.AddArtifact("failing.txt", (_, _, _) => throw new InvalidOperationException("ignored-failure"));
            try { {{run}} } catch (InvalidOperationException) { }
            """);
        await AssertNotPublishedAsync("builder.Build();");
        Assert.True(File.Exists(index));
        Directory.Delete(Path.Combine(fixture.Site, "dist"), recursive: true);
        await AssertNotPublishedAsync("builder.Build();");

        async Task AssertNotPublishedAsync(string ending)
        {
            fixture.Write("Site/Program.cs", program.Replace(run, ending, StringComparison.Ordinal));
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PublishAsync());
            Assert.Contains("error KIJI1002", failure.Message, StringComparison.Ordinal);
            Assert.Contains(run, failure.Message, StringComparison.Ordinal);
        }
    });

    [Fact]
    public Task Publish_OverlappingAnotherPublish_ExplainsItsOwnFailure() => fixture.ScenarioAsync(async () =>
    {
        const string project = "Site/PackageSite.csproj";
        fixture.Replace(project, "</Project>", """
              <ItemGroup><RuntimeHostConfigurationOption Include="Site.Run" Value="$(Run)" /></ItemGroup>
            </Project>
            """);
        fixture.Write("Site/BoundaryPage.razor", """
            @page "/boundary/"
            <ErrorBoundary><Failing /></ErrorBoundary>
            """);
        fixture.Write("Site/Failing.razor", """
            @code { protected override void OnInitialized() => throw new InvalidOperationException($"caught-{AppContext.GetData("Site.Run")}"); }
            """);
        fixture.Replace("Site/Program.cs", "await builder.Build().RunAsync();", """
            await builder.Build().RunAsync();
            if (AppContext.GetData("Site.Run") is "first")
            {
                File.WriteAllText("first-generated", "");
                while (!File.Exists("second-finished")) { await Task.Delay(50); }
            }
            throw new InvalidOperationException($"failed-{AppContext.GetData("Site.Run")}");
            """);
        await fixture.DotnetAsync("build", project, "-c", "Release");

        var first = PublishAsync("first");
        while (!File.Exists(Path.Combine(fixture.Site, "first-generated")) && !first.IsCompleted) { await Task.Delay(50); }
        var firstRun = Directory.GetParent(Assert.Single(
            Directory.GetFiles(Path.Combine(fixture.Site, "obj"), "publish.runtimeconfig.json", SearchOption.AllDirectories)))!;
        var runs = firstRun.Parent!;
        runs.CreateSubdirectory("stopped").LastWriteTime = DateTime.Now.AddDays(-2);
        var second = await PublishAsync("second");
        fixture.Write("Site/second-finished", "");

        AssertExplains(await first, "first", other: "second");
        AssertExplains(second, "second", other: "first");
        Assert.Empty(runs.GetDirectories());

        async Task<string> PublishAsync(string run)
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.DotnetAsync(
                "publish", project, "-c", "Release", "--no-build", "-o", fixture.WorkPath(run), $"-p:Run={run}", "-v", "q", "--tl:off"));
            return failure.Message;
        }

        static void AssertExplains(string output, string run, string other)
        {
            Assert.Contains($"KIJI1010: /boundary/: System.InvalidOperationException: caught-{run}", output, StringComparison.Ordinal);
            Assert.Contains($"KIJI1009: System.InvalidOperationException: failed-{run}", output, StringComparison.Ordinal);
            Assert.DoesNotContain($"caught-{other}", output, StringComparison.Ordinal);
            Assert.DoesNotContain($"failed-{other}", output, StringComparison.Ordinal);
        }
    });

    [Fact]
    public Task Publish_Edit_AndClean() => fixture.ScenarioAsync(async () =>
    {
        fixture.Write("Site/content/nested/source.cs", "This content is not valid C#.");
        fixture.Write("Site/content/nested/Source.razor", "@code { This content is not valid C#. }");
        fixture.Write("Site/wwwroot/content/public.txt", "Public content asset");
        fixture.Write("Site/wwwroot/selected.txt", "All-kind fallback");
        fixture.Write("Site/wwwroot/publish-variant.txt", "Publish-kind replacement");
        fixture.Write("Site/Directory.Build.targets", """
            <Project>
              <Target Name="ConfigurePublishVariant" AfterTargets="ResolvePublishStaticWebAssets">
                <ItemGroup>
                  <StaticWebAsset Condition="'%(Filename)%(Extension)' == 'selected.txt'" RelativePath="selected.txt" />
                  <StaticWebAsset Condition="'%(Filename)%(Extension)' == 'publish-variant.txt'"
                                  RelativePath="selected.txt" AssetKind="Publish" CopyToPublishDirectory="Never" />
                </ItemGroup>
              </Target>
            </Project>
            """);
        fixture.Write("Site/BoundaryPage.razor", """
            @page "/boundary/"
            <ErrorBoundary>
                <ChildContent><FailingChild /></ChildContent>
                <ErrorContent><p>Boundary fallback</p></ErrorContent>
            </ErrorBoundary>
            """);
        fixture.Write("Site/FailingChild.razor", """
            @using Microsoft.Extensions.Logging
            @inject ILogger<FailingChild> Logger
            @code {
                protected override void OnInitialized()
                {
                    Logger.LogInformation("boundary-publish-information");
                    throw new InvalidOperationException("boundary-publish-warning");
                }
            }
            """);

        var output = await fixture.PublishAsync();

        Assert.Contains("Unhandled exception rendering component: boundary-publish-warning", output, StringComparison.Ordinal);
        Assert.DoesNotContain("boundary-publish-information", output, StringComparison.Ordinal);
        Assert.Matches(@"Generated \d+ pages \(\d+ unchanged, skipped", output);
        Assert.DoesNotContain("Unchanged: ", output, StringComparison.Ordinal);
        Assert.Contains("Boundary fallback", Read("boundary/index.html"), StringComparison.Ordinal);

        var html = Read("index.html");
        Assert.Contains("<title>First article</title>", html, StringComparison.Ordinal);
        Assert.Contains("Original body.", html, StringComparison.Ordinal);
        Assert.Matches("<p b-[a-z0-9]+>Hello</p>", html);
        Assert.Contains("color: teal", Read("PackageSite.styles.css"), StringComparison.Ordinal);
        Assert.Contains("Linked asset original.", Read("nested/linked.txt"), StringComparison.Ordinal);
        Assert.Equal("Public content asset", Read("content/public.txt"));
        Assert.False(File.Exists(Path.Combine(fixture.Site, "dist", "selected.txt")));
        var rclCss = Regex.Match(Read("PackageSite.styles.css"), "@import '([^']+)'").Groups[1].Value;
        Assert.Contains("color: purple", Read(rclCss), StringComparison.Ordinal);
        Assert.Contains("export const library = true", File.ReadAllText(PublicFile(AssetUrl(html, "library"))), StringComparison.Ordinal);
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(fixture.Site, "dist"), "*.webp", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(Path.Combine(fixture.Site, "dist"), "*.dll", SearchOption.AllDirectories));
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.Combine(fixture.Site, "dist"), "*", SearchOption.AllDirectories),
            path => Path.GetExtension(path) is ".gz" or ".br");

        var oldUrl = AssetUrl(html);
        fixture.Replace("Site/content/article.md", "Original body.", "Edited body.");
        fixture.Replace("Site/wwwroot/app.js", "original", "modified");
        fixture.Replace("Site/assets/linked.txt", "original", "modified");
        fixture.Replace("Library/Card.resx", "Hello", "Welcome");
        fixture.Write("Site/dist/stray/manual.txt", "Not published");
        await fixture.PublishAsync("-p:CompressionEnabled=true");
        Assert.False(Directory.Exists(Path.Combine(fixture.Site, "dist", "stray")));
        html = Read("index.html");
        Assert.Contains("Edited body.", html, StringComparison.Ordinal);
        Assert.Contains("Linked asset modified.", Read("nested/linked.txt"), StringComparison.Ordinal);
        Assert.Matches("<p b-[a-z0-9]+>Welcome</p>", html);
        Assert.NotEqual(oldUrl, AssetUrl(html));
        Assert.False(File.Exists(PublicFile(oldUrl)));
        Assert.Contains("modified", File.ReadAllText(PublicFile(AssetUrl(html))), StringComparison.Ordinal);

        await using (var server = RunningCommand.Start(Path.GetDirectoryName(fixture.Site)!,
            "run", "--project", "Site/PackageSite.csproj", "-c", "Release", "--no-build",
            "-e", "KIJI_OUTPUT=inherited-output", "-e", "Kiji.OutputPath=inherited-output",
            "--", "--urls", "http://127.0.0.1:0"))
        {
            using var client = new HttpClient { BaseAddress = await server.AddressAsync() };
            Assert.Contains("Edited body.", await client.GetStringAsync("/kiji/"), StringComparison.Ordinal);
        }

        Assert.Contains("published worker", Read("service-worker.js"), StringComparison.Ordinal);
        var manifestText = Read("service-worker-assets.js");
        using var manifest = JsonDocument.Parse(manifestText[manifestText.IndexOf('{')..].Trim().TrimEnd(';'));
        var page = Assert.Single(manifest.RootElement.GetProperty("assets").EnumerateArray(), asset => asset.GetProperty("url").GetString() == "index.html");
        Assert.Equal("sha256-" + Convert.ToBase64String(SHA256.HashData(File.ReadAllBytes(Path.Combine(fixture.Site, "dist/index.html")))), page.GetProperty("hash").GetString());
        Assert.Equal(Read("index.html"), Decompress("index.html.gz"));
        Assert.True(File.Exists(PublicFile(AssetUrl(Read("index.html"), "library")) + ".gz"));
        var damaged = Path.Combine(fixture.Site, "dist", "index.html.gz");
        var compressedStamps = CompressedStamps().Remove("index.html.gz");
        File.SetLastWriteTimeUtc(Path.Combine(fixture.Site, "dist", "service-worker.js"), DateTime.UnixEpoch);
        File.SetLastWriteTimeUtc(Path.Combine(fixture.Site, "dist", "service-worker-assets.js"), DateTime.UnixEpoch);
        using (var gzip = new GZipStream(File.Create(damaged), CompressionLevel.Fastest)) { gzip.Write("damaged"u8); }
        await fixture.DotnetAsync("publish", "Site/PackageSite.csproj", "-c", "Release", "-o", fixture.WorkPath("other-dist"), "-p:CompressionEnabled=true");
        await fixture.PublishAsync("-p:CompressionEnabled=true");
        Assert.Equal(Read("index.html"), Decompress("index.html.gz"));
        Assert.Empty(compressedStamps.Except(CompressedStamps()));

        fixture.Write("Site/UnregisteredPage.razor", """
            @page "/unregistered/{Slug}/"
            @code { [Parameter] public string Slug { get; set; } = ""; }
            """);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PublishAsync());
        Assert.Matches(@"InvalidOperationException: Page component '[^']*UnregisteredPage'.*AddPageParameters<UnregisteredPage>", failure.Message);
        File.Delete(Path.Combine(fixture.Site, "UnregisteredPage.razor"));

        fixture.Replace("Site/PackageSite.csproj", "wwwroot/service-worker.js", "worker/service-worker.js");
        Directory.CreateDirectory(Path.Combine(fixture.Site, "worker"));
        File.Move(Path.Combine(fixture.Site, "wwwroot", "service-worker.js"), Path.Combine(fixture.Site, "worker", "service-worker.js"));

        fixture.Write("Site/LoggingPage.razor", """
            @page "/logging/"
            @using Microsoft.Extensions.Logging
            @inject ILogger<LoggingPage> Logger
            <p>Log-only result</p>
            @code { protected override void OnInitialized() => Logger.LogError("error: logging-page-error"); }
            """);
        Assert.Contains("error: logging-page-error", await fixture.PublishAsync("-warnaserror"), StringComparison.Ordinal);
        Assert.Contains("Log-only result", Read("logging/index.html"), StringComparison.Ordinal);
        Assert.Contains("published worker", Read("worker/service-worker.js"), StringComparison.Ordinal);
        Assert.DoesNotContain("published worker", File.ReadAllText(Path.Combine(fixture.Site, "worker", "service-worker.js")), StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(fixture.Site, "dist", "service-worker.js")));
        Assert.Empty(CompressedStamps());

        var jitProfile = Assert.Single(Directory.GetFiles(Path.Combine(fixture.Site, "obj"), "publish.jitprofile", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(fixture.Site, ".kiji", "jit", "publish.jitprofile")));
        Assert.True(File.Exists(Path.Combine(fixture.Site, ".kiji", "jit", "publish.jitprofile.stamp")));
        Assert.Contains("external-value-1", Read("index.html"), StringComparison.Ordinal);
        fixture.Write("Site/value.txt", "external-value-2");
        await fixture.DotnetAsync("clean", "Site/PackageSite.csproj", "-c", "Release");
        Assert.False(Directory.Exists(Path.Combine(fixture.Site, ".kiji")));
        Assert.False(File.Exists(jitProfile));
        await fixture.PublishAsync();
        Assert.Contains("external-value-2", Read("index.html"), StringComparison.Ordinal);

        fixture.Write("Site/dist/.git", "gitdir: ../.git/worktrees/dist");
        var worktree = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.PublishAsync());
        Assert.Contains("contains .git", worktree.Message, StringComparison.Ordinal);
        Assert.Contains("external-value-2", Read("index.html"), StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(fixture.Site, "dist", ".git")));
    });

    [Fact]
    public Task Republish_ReplacesCompressedFilesAndServiceWorkerAndLeavesAHardLinkedBackupAlone() => fixture.ScenarioAsync(async () =>
    {
        var dist = Path.Combine(fixture.Site, "dist");
        string[] changing = ["index.html", "index.html.gz", "index.html.br", "service-worker-assets.js", "service-worker-assets.js.gz", "service-worker.js", "service-worker.js.br"];
        await fixture.PublishAsync("-p:CompressionEnabled=true");
        foreach (var (readOnly, before, after) in new[] { (false, "Original body.", "Second body."), (true, "Second body.", "Third body.") })
        {
            var published = changing.ToDictionary(file => file, file => File.ReadAllBytes(Path.Combine(dist, file)));
            var backup = Directory.CreateDirectory(fixture.WorkPath(readOnly ? "read-only-backup" : "backup")).FullName;
            foreach (var file in changing)
            {
                var (link, output) = (Path.Combine(backup, file), Path.Combine(dist, file));
                await (OperatingSystem.IsWindows()
                    ? RunningCommand.RunProgramAsync("cmd", backup, "/d", "/c", "mklink", "/H", link, output)
                    : RunningCommand.RunProgramAsync("ln", backup, output, link));
                new FileInfo(output).IsReadOnly = readOnly;
            }
            fixture.Replace("Site/content/article.md", before, after);

            await fixture.PublishAsync("-p:CompressionEnabled=true");

            Assert.Contains(after, Read("index.html"), StringComparison.Ordinal);
            Assert.Equal(Read("index.html"), Decompress("index.html.gz"));
            Assert.Equal(Read("service-worker-assets.js"), Decompress("service-worker-assets.js.gz"));
            Assert.Contains(Convert.ToBase64String(SHA256.HashData(File.ReadAllBytes(Path.Combine(dist, "index.html")))),
                Regex.Unescape(Read("service-worker-assets.js")), StringComparison.Ordinal);
            Assert.Empty(Directory.GetFiles(dist, "*tmp", SearchOption.AllDirectories));
            foreach (var file in changing)
            {
                var copy = new FileInfo(Path.Combine(backup, file));
                Assert.NotEqual(published[file], await File.ReadAllBytesAsync(Path.Combine(dist, file)));
                Assert.Equal(published[file], await File.ReadAllBytesAsync(copy.FullName));
                Assert.Equal(readOnly, copy.IsReadOnly);
                copy.IsReadOnly = false;
            }
        }
    });

    [Fact]
    public Task Publish_SiteReferencingSkiaSharp_UsesItsSkiaSharp() => fixture.ScenarioAsync(async () =>
    {
        const string project = "Site/PackageSite.csproj";
        var (runtimeIdentifier, runtimePackage, _) = await fixture.ResolveRuntimePackageAsync(project);
        if (runtimePackage == $"Kiji.Runtime.{runtimeIdentifier}")
        {
            fixture.Write("FakeSkiaSharp/FakeSkiaSharp.csproj", """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup><PackageId>SkiaSharp</PackageId><AssemblyName>SkiaSharp</AssemblyName><Version>1.0.0</Version></PropertyGroup>
                </Project>
                """);
            await fixture.DotnetAsync("pack", "FakeSkiaSharp/FakeSkiaSharp.csproj", "-c", "Release", "-o", fixture.Feed);
            await fixture.DotnetAsync("pack", "FakeSkiaSharp/FakeSkiaSharp.csproj", "-c", "Release", "-o", fixture.Feed, "-p:Version=99.0.0");
            fixture.Replace(project, "<ItemGroup>", """<ItemGroup><PackageReference Include="SkiaSharp" Version="1.0.0" />""");
            var older = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.DotnetAsync("build", project, "-c", "Release"));
            Assert.Contains("KIJI1008", older.Message, StringComparison.Ordinal);
            fixture.Replace(project, "Version=\"1.0.0\"", "Version=\"99.0.0\"");
            var newerWithoutNative = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.DotnetAsync("build", project, "-c", "Release"));
            Assert.Contains("KIJI1008", newerWithoutNative.Message, StringComparison.Ordinal);
            fixture.Replace(project, "Version=\"99.0.0\"", $"Version=\"{fixture.SkiaSharpVersion}\"");
        }
        else
        {
            fixture.Replace(project, "<ItemGroup>", $"""<ItemGroup><PackageReference Include="SkiaSharp" Version="{fixture.SkiaSharpVersion}" />""");
        }

        await fixture.PublishAsync();

        Assert.NotEmpty(Directory.GetFiles(Path.Combine(fixture.Site, "dist"), "*.webp", SearchOption.AllDirectories));
        var buildDirectory = Path.Combine(fixture.Site, "bin", "Release", fixture.ConsumerFramework, runtimeIdentifier);
        using var dependencies = JsonDocument.Parse(File.ReadAllText(Path.Combine(buildDirectory, "PackageSite.deps.json")));
        var libraries = dependencies.RootElement.GetProperty("targets").EnumerateObject()
            .Single(target => target.Name.EndsWith("/" + runtimeIdentifier, StringComparison.Ordinal)).Value.EnumerateObject().ToArray();
        Assert.Equal($"SkiaSharp/{fixture.SkiaSharpVersion}", Assert.Single(Supplying(libraries, "runtime", "SkiaSharp")));
        Assert.Equal(OperatingSystem.IsLinux(), Assert.Single(Supplying(libraries, "native", "libSkiaSharp")).StartsWith("Kiji.Runtime.", StringComparison.Ordinal));
    });

    [Fact]
    public Task PortableCache_ReusesPagesAcrossCheckouts() => fixture.ScenarioAsync(async () =>
    {
        Assert.Equal(2, Rendered(await PublishPortableAsync("Portable", "-p:SourceRevisionId=first")));
        Assert.Contains("/_/source/Article.razor", ReadPortable("Portable", "first/index.html"), StringComparison.Ordinal);

        fixture.CopyProject("Portable", "Checkout/Portable");
        Assert.Equal(0, Rendered(await PublishPortableAsync("Checkout/Portable", "-p:SourceRevisionId=second")));
        Assert.Equal(PublishedFiles("Portable"), PublishedFiles("Checkout/Portable"));

        fixture.Replace("Checkout/Portable/Article.razor.css", "navy", "teal");
        Assert.Equal(0, Rendered(await PublishPortableAsync("Checkout/Portable")));
        Assert.Contains("color: teal", ReadPortable("Checkout/Portable", "Portable.styles.css"), StringComparison.Ordinal);

        fixture.Replace("Checkout/Portable/Article.razor", "<strong>", "<p>Changed code</p><strong>");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Checkout/Portable")));

        fixture.Replace("Portable/Portable.csproj", "</Project>", """<ItemGroup><ProjectReference Include="../Library/Library.csproj" /></ItemGroup></Project>""");
        fixture.Write("Library/Label.cs", """namespace Library; public static class Label { public static string Text => "Library first"; }""");
        fixture.Replace("Portable/Article.razor", "<small>", "<p>@Library.Label.Text</p><small>");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Portable")));
        fixture.Replace("Library/Label.cs", "Library first", "Library edited");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Portable")));
        Assert.Contains("Library edited", ReadPortable("Portable", "first/index.html"), StringComparison.Ordinal);
    });

    [Fact]
    public Task Publish_AfterTranslationOrRuntimeSettingEdit_RendersPages() => fixture.ScenarioAsync(async () =>
    {
        fixture.Replace("Portable/Portable.csproj", "</Project>", """<ItemGroup><ProjectReference Include="../Library/Library.csproj" /></ItemGroup></Project>""");
        fixture.Write("Library/Label.cs", """
            namespace Library;
            public static class Label
            {
                public static string? Text => new System.Resources.ResourceManager(typeof(Label)).GetString("Text", System.Globalization.CultureInfo.GetCultureInfo("ja"));
            }
            """);
        fixture.Write("Library/Label.ja.resx", """<root><data name="Text"><value>Translation first</value></data></root>""");
        fixture.Write("Portable/runtimeconfig.template.json", """{ "configProperties": { "Portable.Setting": "Setting first" } }""");
        fixture.Replace("Portable/Article.razor", "<small>", """<p>@Library.Label.Text, @AppContext.GetData("Portable.Setting")</p><small>""");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Portable")));
        Assert.Contains("Translation first, Setting first", ReadPortable("Portable", "first/index.html"), StringComparison.Ordinal);

        fixture.Replace("Library/Label.ja.resx", "first", "edited");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Portable")));
        Assert.Contains("Translation edited, Setting first", ReadPortable("Portable", "first/index.html"), StringComparison.Ordinal);

        fixture.Replace("Portable/runtimeconfig.template.json", "first", "edited");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Portable")));
        Assert.Contains("Translation edited, Setting edited", ReadPortable("Portable", "first/index.html"), StringComparison.Ordinal);
        Assert.Equal(0, Rendered(await PublishPortableAsync("Portable")));
    });

    [Fact]
    public Task Publish_FormatsWithTheCultureOfTheSite_NotOfTheSystem() => fixture.ScenarioAsync(async () =>
    {
        fixture.Write("Portable/Culture.razor", """
            @page "/culture/"
            <p>@(1234.5) on @(new DateTime(2026, 1, 2).ToString("d")), UI '@System.Globalization.CultureInfo.CurrentUICulture.Name'</p>
            """);
        Assert.Equal(3, Rendered(await PublishPortableAsync("Portable")));
        Assert.Contains("<p>1234.5 on 01/02/2026, UI ''</p>", System.Net.WebUtility.HtmlDecode(ReadPortable("Portable", "culture/index.html")), StringComparison.Ordinal);

        fixture.Replace("Portable/Program.cs", "var builder", """
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo("ja");
            var builder
            """);
        Assert.Equal(3, Rendered(await PublishPortableAsync("Portable")));
        Assert.Contains("<p>1234,5 on 02/01/2026, UI 'ja'</p>", System.Net.WebUtility.HtmlDecode(ReadPortable("Portable", "culture/index.html")), StringComparison.Ordinal);
    });

    [Fact]
    public Task PortableCache_ReusesPagesAcrossContinuousIntegrationClones() => fixture.ScenarioAsync(async () =>
    {
        const string ci = "-p:ContinuousIntegrationBuild=true";
        fixture.CopyProject("Portable", "Repository/site");
        await GitAsync("Repository", "init", "--quiet");
        await GitAsync("Repository", "config", "core.autocrlf", "false");
        await GitAsync("Repository", "remote", "add", "origin", "https://github.com/example/kiji-cache-fixture.git");
        await GitAsync("Repository", "add", "--", "site");
        await GitAsync("Repository", "-c", "user.name=Fixture", "-c", "user.email=fixture@example.invalid", "commit", "--quiet", "-m", "Fixture");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Repository/site", ci)));
        Assert.Contains("/_/source/Article.razor", ReadPortable("Repository/site", "first/index.html"), StringComparison.Ordinal);

        await GitAsync(".", "-c", "core.autocrlf=false", "clone", "--quiet", "--local", "Repository", "Clone");
        await GitAsync("Clone", "remote", "set-url", "origin", "https://github.com/example/kiji-cache-fixture.git");
        fixture.CopyProject("Repository/site/.kiji", "Clone/site/.kiji");
        Assert.Equal(0, Rendered(await PublishPortableAsync("Clone/site", ci)));
        Assert.Equal(PublishedFiles("Repository/site"), PublishedFiles("Clone/site"));

        fixture.Write("Clone/site/Directory.Build.targets", """
            <Project>
              <Target Name="UseRepositoryPathMap" BeforeTargets="_SetPathMapFromSourceRoots">
                <PropertyGroup><PathMap /></PropertyGroup>
              </Target>
            </Project>
            """);
        Assert.Equal(2, Rendered(await PublishPortableAsync("Clone/site", ci)));
        Assert.Contains("/_/site/Article.razor", ReadPortable("Clone/site", "first/index.html"), StringComparison.Ordinal);

        fixture.CopyProject("Clone/site", "Clone/moved");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Clone/moved", ci)));
        Assert.Contains("/_/moved/Article.razor", ReadPortable("Clone/moved", "first/index.html"), StringComparison.Ordinal);
    });

    [Fact]
    public Task BuildModes_KeepSiteIdentity_AndLeaveOtherProjectsUnchanged() => fixture.ScenarioAsync(async () =>
    {
        const string project = "Portable/Portable.csproj";
        await fixture.DotnetAsync("build", project, "-c", "Release", "-p:SourceRevisionId=modes");
        var release = ReadIdentity("Release");
        Assert.Null(release.PdbPath);
        await fixture.DotnetAsync("publish", project, "-c", "Release", "-p:SourceRevisionId=modes");
        Assert.Equal(release, ReadIdentity("Release"));
        await fixture.DotnetAsync("publish", project, "-c", "Release", "-p:SourceRevisionId=modes", "--no-build");
        Assert.Equal(release, ReadIdentity("Release"));

        await fixture.DotnetAsync("build", project, "-c", "Debug");
        var (_, debugPdb) = ReadIdentity("Debug");
        Assert.NotNull(debugPdb);
        Assert.DoesNotContain("/_/source", debugPdb, StringComparison.Ordinal);

        fixture.Write("NonSite/NonSite.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <ItemGroup><PackageReference Include="Kiji" Version="$(KijiPackageVersion)" /></ItemGroup>
            </Project>
            """);
        await fixture.DotnetAsync("restore", "NonSite/NonSite.csproj");
        foreach (var mode in (string[])["-p:OutputType=Library", "-p:IsTestProject=true", "-p:TestProject=true", "-p:IsTestingPlatformApplication=true"])
        {
            var output = await fixture.DotnetAsync("msbuild", "NonSite/NonSite.csproj", "-p:Configuration=Release", "-p:OutputType=Exe", mode,
                "-getProperty:DebugType", "-getProperty:PathMap");
            using var properties = JsonDocument.Parse(output[output.IndexOf('{', StringComparison.Ordinal)..]);
            var values = properties.RootElement.GetProperty("Properties");
            Assert.NotEqual("none", values.GetProperty("DebugType").GetString());
            Assert.DoesNotContain("/_/source", values.GetProperty("PathMap").GetString(), StringComparison.Ordinal);
        }
    });

    [Fact]
    public Task RazorClassLibraryPackage_PublishesAssetsUnderPackageId() => fixture.ScenarioAsync(async () =>
    {
        fixture.Replace("Library/Library.csproj", "<ItemGroup>", "<PropertyGroup><PackageId>Different.Library.Package</PackageId><Version>1.0.0</Version></PropertyGroup><ItemGroup>");
        await fixture.DotnetAsync("pack", "Library/Library.csproj", "-c", "Release", "-o", fixture.Feed);
        fixture.Replace("Site/PackageSite.csproj", """<ProjectReference Include="../Library/Library.csproj" />""",
            """<PackageReference Include="Different.Library.Package" Version="1.0.0" />""");
        fixture.Replace("Site/Home.razor", "_content/Library/library.js", "_content/Different.Library.Package/library.js");

        await fixture.PublishAsync();

        var html = Read("index.html");
        Assert.Matches("<p b-[a-z0-9]+>Hello</p>", html);
        Assert.StartsWith("/kiji/_content/Different.Library.Package/", AssetUrl(html, "library"), StringComparison.Ordinal);
        Assert.Contains("export const library = true", File.ReadAllText(PublicFile(AssetUrl(html, "library"))), StringComparison.Ordinal);
        var rclCss = Regex.Match(Read("PackageSite.styles.css"), "@import '([^']+)'").Groups[1].Value;
        Assert.StartsWith("_content/Different.Library.Package/", rclCss, StringComparison.Ordinal);
        Assert.Contains("color: purple", Read(rclCss), StringComparison.Ordinal);
    });

    [Theory]
    [InlineData("Microsoft.NET.Sdk.Razor")]
    [InlineData("Microsoft.NET.Sdk.Web")]
    public Task Publish_SiteWithoutOwnAssets_WritesUncompressedPages(string sdk) => fixture.ScenarioAsync(async () =>
    {
        fixture.Write("Minimal/Minimal.csproj", $"""
            <Project Sdk="{sdk}">
              <PropertyGroup><OutputType>Exe</OutputType><UseCurrentRuntimeIdentifier>true</UseCurrentRuntimeIdentifier></PropertyGroup>
              <ItemGroup><PackageReference Include="Kiji" Version="$(KijiPackageVersion)" /></ItemGroup>
            </Project>
            """);
        fixture.Write("Minimal/Program.cs", """
            using Kiji;
            using Microsoft.Extensions.Hosting;
            var builder = StaticSite.CreateBuilder(args);
            builder.UseSiteInfo(new SiteInfo { Name = "Minimal", BaseUrl = new Uri("https://example.test/") });
            await builder.Build().RunAsync();
            """);
        fixture.Write("Minimal/Home.razor", "@page \"/\"\n<h1>Minimal site</h1>");

        await fixture.DotnetAsync("publish", "Minimal/Minimal.csproj", "-c", "Release", "-o", fixture.WorkPath("Minimal/dist"));

        var dist = fixture.WorkPath("Minimal/dist");
        var files = Directory.GetFiles(dist, "*", SearchOption.AllDirectories).Select(Path.GetFileName).ToArray();
        Assert.Contains("<h1>Minimal site</h1>", File.ReadAllText(Path.Combine(dist, "index.html")), StringComparison.Ordinal);
        Assert.DoesNotContain(files, file => Path.GetExtension(file) is ".gz" or ".br");
        if (sdk == "Microsoft.NET.Sdk.Razor") { Assert.Equal(["index.html"], files); }
    }, sdk);

    [Theory]
    [InlineData("Microsoft.NET.Sdk.Razor")]
    [InlineData("Microsoft.NET.Sdk.Web")]
    public Task Watch_ReloadsChanges_AndShowsCompilationErrors(string sdk)
    {
        Assert.SkipWhen(OperatingSystem.IsMacOS(), "dotnet watch stalls GitHub's macOS runners; see the README.");
        return fixture.ScenarioAsync(() => fixture.WatchAsync(async client =>
        {
            var html = await client.GetStringAsync("/kiji/");
            Assert.Contains("/kiji/_kiji/livereload.js", html, StringComparison.Ordinal);
            Assert.DoesNotContain("aspnetcore-browser-refresh.js", html, StringComparison.Ordinal);
            Assert.Contains("Linked asset original.", await client.GetStringAsync("/kiji/nested/linked.txt"), StringComparison.Ordinal);
            await ReloadAsync(client, () => fixture.Replace("Site/content/article.md", "Original body.", "Edited body."));
            Assert.Contains("Edited body.", await client.GetStringAsync("/kiji/"), StringComparison.Ordinal);
            Assert.Contains("Edited body.", await client.GetStringAsync("/kiji/articles/article/"), StringComparison.Ordinal);
            await ReloadAsync(client, () => fixture.Write("Site/content/posts/added.md", """
                ---
                title: Added article
                ---
                Added body.
                """));
            Assert.Contains("Added article", await client.GetStringAsync("/kiji/"), StringComparison.Ordinal);
            Assert.Contains("Added body.", await client.GetStringAsync("/kiji/articles/added/"), StringComparison.Ordinal);
            await ReloadAsync(client, () => File.Delete(Path.Combine(fixture.Site, "content", "posts", "added.md")));
            Assert.DoesNotContain("Added article", await client.GetStringAsync("/kiji/"), StringComparison.Ordinal);
            using var removed = await client.GetAsync("/kiji/articles/added/");
            Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
            await ReloadAsync(client, () => fixture.Replace("Site/wwwroot/app.js", "original", "modified"));
            Assert.Contains("modified", await client.GetStringAsync(AssetUrl(html)), StringComparison.Ordinal);
            await ReloadAsync(client, () => fixture.Replace("Site/Home.razor", "Package consumer", "Updated Razor"));
            Assert.Contains("Updated Razor", await client.GetStringAsync("/kiji/"), StringComparison.Ordinal);
            await ReloadAsync(client, () => fixture.Replace("Site/Home.razor.css", "teal", "magenta"));
            Assert.Contains("magenta", await client.GetStringAsync(AssetUrl(html, "scoped")), StringComparison.Ordinal);
            await ReloadAsync(client, () => fixture.Replace("Library/Card.razor.css", "purple", "orange"));
            var styles = new Uri(client.BaseAddress!, AssetUrl(html, "scoped"));
            var libraryStyles = Regex.Match(await client.GetStringAsync(styles), "@import '([^']+)'").Groups[1].Value;
            Assert.Contains("orange", await client.GetStringAsync(new Uri(styles, libraryStyles)), StringComparison.Ordinal);
            await ReloadAsync(client, () => fixture.Write("Library/wwwroot/added.txt", "Added library asset"));
            Assert.Equal("Added library asset", await client.GetStringAsync("/kiji/_content/Library/added.txt"));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            using var socket = await ConnectReloadAsync(client, timeout.Token);
            await EditAsync(() => fixture.Replace("Site/Home.razor", "Updated Razor", "@MissingMember"), timeout.Token);
            Assert.Contains("MissingMember", await ReceiveAsync(socket, timeout.Token), StringComparison.Ordinal);
            using (var opened = await ConnectReloadAsync(client, timeout.Token))
            {
                Assert.Contains("MissingMember", await ReceiveAsync(opened, timeout.Token), StringComparison.Ordinal);
            }
            await AssertReloadRejectedAsync(client, "https://attacker.example");
            await AssertReloadRejectedAsync(client, "null");
            await AssertReloadRejectedAsync(client, "http://attacker.example", "attacker.example");
            await EditAsync(() => fixture.Replace("Site/Home.razor", "@MissingMember", "Fixed Razor"), timeout.Token);
            bool cleared = false, reloaded = false;
            while (!cleared || !reloaded)
            {
                var message = await ReceiveAsync(socket, timeout.Token);
                if (message == "reload") { Assert.False(reloaded, "Fixing the error reloaded twice."); reloaded = true; }
                else { cleared = message == "[]"; }
            }
            Assert.Contains("Fixed Razor", await client.GetStringAsync("/kiji/"), StringComparison.Ordinal);
        }), sdk);
    }

    [Fact]
    public Task RuntimeConfigTemplate_KeepsItsRuntimeSelection() => fixture.ScenarioAsync(async () =>
    {
        fixture.Write("Portable/runtimeconfig.template.json", """{ /* "} */ "configProperties": { "Site.Mode": "[{\"" }, "rollForwardOnNoCandidateFx": 1 }""");
        Assert.Equal(2, Rendered(await PublishPortableAsync("Portable")));
        await using (var server = RunningCommand.Start(fixture.WorkPath("."),
            "run", "--project", "Portable/Portable.csproj", "-c", "Release", "--no-build", "--", "--urls", "http://127.0.0.1:0"))
        {
            using var client = new HttpClient { BaseAddress = await server.AddressAsync() };
            Assert.Contains("First", await client.GetStringAsync("/first/"), StringComparison.Ordinal);
        }

        fixture.Write("Portable/selection.json", """{ "applyPatches": true }""");
        await PublishPortableAsync("Portable", "-p:UserRuntimeConfig=selection.json");
        fixture.Write("Portable/selection.json", $$"""
            { "frameworks": [
              { "name": "Microsoft.NETCore.App", "version": "{{fixture.ConsumerFramework["net".Length..]}}.0", "rollForwardOnNoCandidateFx": 1 },
              { "name": "Microsoft.AspNetCore.App", "version": "{{fixture.ConsumerFramework["net".Length..]}}.0" }
            ] }
            """);
        await PublishPortableAsync("Portable", "-p:UserRuntimeConfig=selection.json");

        if (fixture.ConsumerFramework == "net10.0")
        {
            foreach (var relaxedJson in (string[])["""{ 'configProperties': { 'a': '"}' }, 'rollForwardOnNoCandidateFx': 1 }""", "{ rollForwardOnNoCandidateFx: 1 }"])
            {
                fixture.Write("Portable/selection.json", relaxedJson);
                await PublishPortableAsync("Portable", "-p:UserRuntimeConfig=selection.json");
            }
        }

        fixture.Write("Portable/runtimeconfig.template.json", """{ "rollForward": "Disable" }""");
        var exactVersion = await Assert.ThrowsAsync<InvalidOperationException>(() => PublishPortableAsync("Portable"));
        Assert.Contains("You must install or update .NET", exactVersion.Message, StringComparison.Ordinal);
    });

    [Fact]
    public Task Restore_ForUnsupportedFramework_NamesTheSupportedOne() => fixture.ScenarioAsync(async () =>
    {
        fixture.Write("Unsupported/Unsupported.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net9.0</TargetFramework><DisableImplicitFrameworkReferences>true</DisableImplicitFrameworkReferences></PropertyGroup>
              <ItemGroup><PackageReference Include="Kiji" Version="$(KijiPackageVersion)" /></ItemGroup>
            </Project>
            """);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.DotnetAsync("restore", "Unsupported/Unsupported.csproj"));

        Assert.Contains("error NU1202", failure.Message, StringComparison.Ordinal);
        Assert.Contains("net10.0", failure.Message, StringComparison.Ordinal);
    });

    [Fact]
    public Task SiteTargetingOlderRuntime_RunsOnNewerRuntimeOnlyWhenItsOwnIsMissing()
    {
        Assert.SkipWhen(fixture.ConsumerFramework == "net10.0", "Needs a consumer SDK newer than .NET 10; see the README.");
        return fixture.ScenarioAsync(async () =>
        {
            const string project = "Portable/Portable.csproj";
            fixture.Replace(project, "<PropertyGroup>", "<PropertyGroup><TargetFramework>net10.0</TargetFramework>");
            fixture.Replace("Portable/Article.razor", "<small>", "<p>net@(Environment.Version.ToString(2))</p><small>");
            fixture.Write("Portable/runtimeconfig.template.json", """{ "configProperties": { "Site.Mode": "rollForward", "rollForward": "nested", "applyPatches": true } }""");
            Assert.Equal(2, Rendered(await PublishPortableAsync("Portable")));
            Assert.Contains(">net10.0<", ReadPortable("Portable", "first/index.html"), StringComparison.Ordinal);

            await fixture.UseOnlyConsumerSdkAsync();
            var expected = $">{fixture.ConsumerFramework}<";
            Assert.Equal(2, Rendered(await PublishPortableAsync("Portable")));
            Assert.Contains(expected, ReadPortable("Portable", "first/index.html"), StringComparison.Ordinal);
            if (!OperatingSystem.IsMacOS())
            {
                await fixture.WatchAsync(async client => Assert.Contains(expected, await client.GetStringAsync("/first/"), StringComparison.Ordinal), project);
            }

            fixture.Replace(project, "<PropertyGroup>", "<PropertyGroup><RollForward>Minor</RollForward>");
            var pinned = await Assert.ThrowsAsync<InvalidOperationException>(() => PublishPortableAsync("Portable"));
            Assert.Contains("Framework: 'Microsoft.NETCore.App', version '10.0.0'", pinned.Message, StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task Cleanup_WaitsForFileLockRelease()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows prevents deletion while a file is open without delete sharing.");
        FileStream? heldFile = null;
        var cleanup = fixture.ScenarioAsync(() =>
        {
            heldFile = File.Open(Path.Combine(fixture.Site, "Home.razor"), FileMode.Open, FileAccess.Read, FileShare.Read);
            return Task.CompletedTask;
        });
        try
        {
            Assert.NotNull(heldFile);
            Assert.False(cleanup.IsCompleted, "Cleanup must wait for the file lock to be released.");
        }
        finally
        {
            heldFile?.Dispose();
            await cleanup;
        }
        Assert.False(Directory.Exists(fixture.Site));
    }

    private Task<string> PublishPortableAsync(string project, params string[] options) =>
        fixture.DotnetAsync(["publish", project, "-c", "Release", "-o", fixture.WorkPath(Path.Combine(project, "dist")), .. options]);

    private static int Rendered(string output)
    {
        var summary = Regex.Match(output, @"Generated (\d+) pages \((\d+) unchanged, skipped, (\d+) re-rendered but unchanged\)");
        Assert.True(summary.Success, output);
        return int.Parse(summary.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)
            + int.Parse(summary.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string[] Supplying(JsonProperty[] libraries, string kind, string file) => [.. libraries
        .Where(library => library.Value.TryGetProperty(kind, out var assets)
            && assets.EnumerateObject().Any(asset => Path.GetFileNameWithoutExtension(asset.Name) == file))
        .Select(library => library.Name)];

    private string[] RestoredLibraries(string project)
    {
        using var assets = JsonDocument.Parse(File.ReadAllText(fixture.WorkPath(Path.Combine(project, "obj", "project.assets.json"))));
        return [.. assets.RootElement.GetProperty("libraries").EnumerateObject().Select(library => library.Name)];
    }

    private string ReadPortable(string project, string relative) => File.ReadAllText(fixture.WorkPath(Path.Combine(project, "dist", relative)));

    private string[] PublishedFiles(string project)
    {
        var dist = fixture.WorkPath(Path.Combine(project, "dist"));
        return [.. Directory.GetFiles(dist, "*", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(dist, file).Replace('\\', '/') + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file))))
            .Order(StringComparer.Ordinal)];
    }

    private (Guid Mvid, string? PdbPath) ReadIdentity(string configuration)
    {
        var assembly = Assert.Single(Directory.GetFiles(fixture.WorkPath(Path.Combine("Portable", "bin", configuration)), "Portable.dll", SearchOption.AllDirectories),
            path => Path.GetFileName(Path.GetDirectoryName(path)) != "publish");
        using var stream = File.OpenRead(assembly);
        using var reader = new PEReader(stream);
        var metadata = reader.GetMetadataReader();
        var codeView = reader.ReadDebugDirectory().Where(entry => entry.Type == DebugDirectoryEntryType.CodeView).ToArray();
        return (metadata.GetGuid(metadata.GetModuleDefinition().Mvid), codeView.Length == 0 ? null : reader.ReadCodeViewDebugDirectoryData(codeView[0]).Path);
    }

    private Task<string> GitAsync(string directory, params string[] arguments) => RunningCommand.RunProgramAsync("git", fixture.WorkPath(directory), arguments);

    private string Read(string relative) => File.ReadAllText(Path.Combine(fixture.Site, "dist", relative));
    private ImmutableDictionary<string, DateTime> CompressedStamps() => Directory.EnumerateFiles(Path.Combine(fixture.Site, "dist"), "*", SearchOption.AllDirectories)
        .Where(path => Path.GetExtension(path) is ".gz" or ".br").ToImmutableDictionary(path => Path.GetRelativePath(Path.Combine(fixture.Site, "dist"), path), File.GetLastWriteTimeUtc);
    private string Decompress(string relative)
    {
        using var reader = new StreamReader(new GZipStream(File.OpenRead(Path.Combine(fixture.Site, "dist", relative)), CompressionMode.Decompress));
        return reader.ReadToEnd();
    }
    private string PublicFile(string url) => Path.Combine(fixture.Site, "dist", Uri.UnescapeDataString(url["/kiji/".Length..]));
    private static string AssetUrl(string html, string id = "asset") => WebUtility.HtmlDecode(Regex.Match(html, $"id=\"{id}\" href=\"([^\"]+)\"").Groups[1].Value);

    private static async Task ReloadAsync(HttpClient client, Action edit)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        using var socket = await ConnectReloadAsync(client, timeout.Token);
        await EditAsync(edit, timeout.Token);
        var buffer = new byte[64];
        var received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
        Assert.Equal("reload", Encoding.UTF8.GetString(buffer, 0, received.Count));
        var duplicate = socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
        Assert.NotSame(duplicate, await Task.WhenAny(duplicate, Task.Delay(1000, timeout.Token)));
        socket.Abort();
        try { await duplicate; }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
    }

    private static async Task<ClientWebSocket> ConnectReloadAsync(HttpClient client, CancellationToken cancellationToken)
    {
        var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", client.BaseAddress!.GetLeftPart(UriPartial.Authority));
        await socket.ConnectAsync(new UriBuilder(client.BaseAddress!) { Scheme = "ws", Path = "/kiji/_kiji/reload" }.Uri, cancellationToken);
        return socket;
    }

    private static async Task AssertReloadRejectedAsync(HttpClient client, string origin, string? host = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/kiji/_kiji/reload");
        request.Headers.Connection.Add("Upgrade");
        request.Headers.Upgrade.ParseAdd("websocket");
        request.Headers.Add("Sec-WebSocket-Version", "13");
        request.Headers.Add("Sec-WebSocket-Key", "dGhlIHNhbXBsZSBub25jZQ==");
        request.Headers.Add("Origin", origin);
        request.Headers.Host = host;
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(host is null ? HttpStatusCode.Forbidden : HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task EditAsync(Action edit, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try { edit(); return; }
            catch (IOException exception) when ((exception.HResult & 0xffff) is 32 or 33 && attempt < 40) { await Task.Delay(25, cancellationToken); }
        }
    }

    private static async Task<string> ReceiveAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        using var message = new MemoryStream();
        var buffer = new byte[4096];
        WebSocketReceiveResult received;
        do
        {
            received = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken);
            message.Write(buffer, 0, received.Count);
        } while (!received.EndOfMessage);
        return Encoding.UTF8.GetString(message.ToArray());
    }
}

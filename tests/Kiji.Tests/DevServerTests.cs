using System.Net;
using System.Net.WebSockets;
using System.Text;
using Kiji.Markdown;
using Kiji.Paths;
using Kiji.Tests.TestSite;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Kiji.Tests;

public sealed class DevServerTests : IAsyncDisposable
{
    private readonly string _testDir = Directory.CreateTempSubdirectory("kiji-dev-server-").FullName;
    private readonly string _contentsDir;
    private readonly string _staticDir;
    private TestSiteHost? _app;
    private int _contentLoads;

    public DevServerTests()
    {
        _contentsDir = Path.Combine(_testDir, "content");
        _staticDir = Path.Combine(_testDir, "wwwroot");
        Directory.CreateDirectory(_contentsDir);
        Directory.CreateDirectory(_staticDir);
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
        {
            await _app.DisposeAsync();
        }

        Directory.Delete(_testDir, recursive: true);
    }

    [Theory]
    [InlineData(true, null, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)]
    public async Task Serve_DefaultReporterUsesTheWebHostConfiguration(
        bool suppressEmoji, bool? redirected, bool color)
    {
        await File.WriteAllTextAsync(Path.Combine(_testDir, "appsettings.Development.json"), """
            { "DOTNET_WATCH_SUPPRESS_EMOJIS": true, "NO_COLOR": true, "TERM": "dumb" }
            """);
        var builder = TestSiteFactory.CreateSite(_testDir, _staticDir, outputPath: null);
        _app = builder.BuildSite();
        using var output = new StringWriter();
        string[] args = [.. TestUrls.EphemeralPort,
            "--DOTNET_WATCH_SUPPRESS_EMOJIS", suppressEmoji ? "true" : "false",
            "--NO_COLOR", "false", "--TERM", "xterm"];

        var (server, web) = await _app.StartDevServerAsync(args, CancellationToken.None,
            statusOutput: output, isOutputRedirected: redirected);
        await using (server)
        {
            var log = output.ToString();
            Assert.Contains("Dev server started at", log, StringComparison.Ordinal);
            Assert.Contains(web.Urls.First(), log, StringComparison.Ordinal);
            Assert.Equal(!suppressEmoji, log.Contains("🚀", StringComparison.Ordinal));
            Assert.Equal(suppressEmoji, log.Contains("[Started]", StringComparison.Ordinal));
            Assert.Equal(color, log.Contains('\u001b'));
        }
    }

    [Fact]
    public async Task ContentRefresh_DoesNotCancelOrWaitForResponseTransmission()
    {
        await using var served = await ServeAsync();
        await using var body = new BlockingResponseStream();
        var context = new Microsoft.AspNetCore.Http.DefaultHttpContext();
        context.Request.Path = "/";
        context.Response.Body = body;
        var response = served.Server.HandlePageAsync(context);
        try
        {
            await body.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await served.Server.ReloadAfterCodeUpdateAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.False(response.IsCompleted);
            Assert.Equal(HttpStatusCode.OK, (await served.Client.GetAsync("/")).StatusCode);
            body.Release.SetResult();
            await response.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Contains("</html>", Encoding.UTF8.GetString(body.ToArray()), StringComparison.Ordinal);
            await served.Server.DisposeAsync();
            var stopped = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            await served.Server.HandlePageAsync(stopped);
            Assert.Equal(503, stopped.Response.StatusCode);
        }
        finally
        {
            body.Release.TrySetResult();
            await response.WaitAsync(TimeSpan.FromSeconds(10));
        }
    }

    [Fact]
    public async Task Serve_RendersPageOnDemandWithLiveReloadScript()
    {
        using var logs = new StringWriter();
        await using var served = await ServeAsync(logs);

        var response = await served.Client.GetAsync("/");
        var html = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("<title>Home - zzzkan.me</title>", html, StringComparison.Ordinal);
        Assert.Contains("/_kiji/livereload.js", html, StringComparison.Ordinal);

        var blogResponse = await served.Client.GetAsync("/blog/hello-world/");
        var blogHtml = await blogResponse.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, blogResponse.StatusCode);
        Assert.Contains("<h1>Hello World</h1>", blogHtml, StringComparison.Ordinal);
        Assert.Contains("href=\"https://example.com/blog/hello-world/\"", blogHtml, StringComparison.Ordinal);

        foreach (var path in new[] { "/Blog/", "/Blog/Hello-World/", "/no-such-page/", "/missing.html", "/not-found/" })
        {
            using var missing = await served.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Equal("text/html", missing.Content.Headers.ContentType?.MediaType);
            Assert.Contains("<h1>404</h1>", await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        using var notFound = await served.Client.GetAsync("/404.html");
        var notFoundHtml = await notFound.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, notFound.StatusCode);
        Assert.Contains("<h1>404</h1>", notFoundHtml, StringComparison.Ordinal);
        Assert.Contains("/_kiji/livereload.js", notFoundHtml, StringComparison.Ordinal);

        var output = logs.ToString();
        Assert.Contains("Dev server started at", output, StringComparison.Ordinal);
        Assert.Contains("Watching static assets.", output, StringComparison.Ordinal);
        Assert.Contains("Watching content:", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_RedirectsMissingTrailingSlashPreservingQuery()
    {
        await using var served = await ServeAsync();

        var response = await served.Client.GetAsync("/blog?tag=a%20b");

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        Assert.Equal("/blog/?tag=a%20b", response.Headers.Location!.OriginalString);

        var untrustedQuery = await served.Client.GetAsync("/blog?//evil.example");

        Assert.Equal(HttpStatusCode.Found, untrustedQuery.StatusCode);
        Assert.Equal("/blog/?//evil.example", untrustedQuery.Headers.Location!.OriginalString);
        Assert.False(untrustedQuery.Headers.Location.IsAbsoluteUri);
    }

    [Fact]
    public async Task Serve_UnicodeRouteAndBasePathMatchBrowserRequests()
    {
        var source = TestArticleContents.CreateSiteInfo();
        var site = new SiteInfo
        {
            BaseUrl = new Uri("https://example.com/日本/"),
            Name = source.Name,
            Description = source.Description,
            Language = source.Language,
            Author = source.Author,
        };
        await using var served = await ServeAsync(site: site, additionalSlug: "日本語");
        var page = "/日本/blog/日本語/";
        var html = await served.Client.GetStringAsync(page);
        Assert.Contains("<h1>Hello World</h1>", html, StringComparison.Ordinal);
        Assert.Contains("href=\"https://example.com/%E6%97%A5%E6%9C%AC/blog/%E6%97%A5%E6%9C%AC%E8%AA%9E/\"", html, StringComparison.Ordinal);
        var redirect = await served.Client.GetAsync("/日本/blog/日本語?q=1");
        Assert.Equal(HttpStatusCode.Found, redirect.StatusCode);
        Assert.Equal("/%E6%97%A5%E6%9C%AC/blog/%E6%97%A5%E6%9C%AC%E8%AA%9E/?q=1", redirect.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Serve_ContentChangeBroadcastsReloadAndServesUpdatedContent()
    {
        using var logs = new StatusLog();
        await using var served = await ServeAsync(logs);

        var initialHtml = await served.Client.GetStringAsync("/blog/hello-world/");
        Assert.Contains("<h1>Hello World</h1>", initialHtml, StringComparison.Ordinal);

        using var socket = await served.ConnectReloadAsync(CancellationToken.None);

        await File.WriteAllTextAsync(Path.Combine(_contentsDir, "hello-world.md"), "---\ntitle: Hello Updated\n---\n");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var buffer = new byte[64];
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        Assert.Equal("reload", Encoding.UTF8.GetString(buffer, 0, result.Count));

        var updatedHtml = await served.Client.GetStringAsync("/blog/hello-world/");
        Assert.Contains("<h1>Hello Updated</h1>", updatedHtml, StringComparison.Ordinal);

        var output = await logs.WaitForAsync("Reloaded 1 browser client(s).", timeout.Token);
        Assert.Contains(output.Split('\n'), line => line.Contains("Content ", StringComparison.Ordinal)
            && line.Contains("hello-world.md", StringComparison.Ordinal));
        Assert.Contains("Reloaded 1 browser client(s).", output, StringComparison.Ordinal);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", timeout.Token);
        Assert.Equal(WebSocketState.Closed, socket.State);
    }

    [Fact]
    public async Task Serve_StopsWhileAPageIsOpen()
    {
        await using var served = await ServeAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var socket = await served.ConnectReloadAsync(timeout.Token);

        await served.Server.DisposeAsync().AsTask().WaitAsync(timeout.Token);

        await Assert.ThrowsAsync<WebSocketException>(() => socket.ReceiveAsync(new byte[64], timeout.Token));
    }

    [Theory]
    [InlineData("https://attacker.example", false)]
    [InlineData("null", false)]
    [InlineData("http://localhost:1", false)]
    [InlineData("http://attacker.example", true)]
    [InlineData(null, true)]
    public async Task Serve_LiveReloadRejectsUntrustedOriginsAndReboundHosts(string? origin, bool reboundHost)
    {
        await using var served = await ServeAsync(site: TestArticleContents.CreateSiteInfoWithBasePath());
        using var request = new HttpRequestMessage(HttpMethod.Get, "/kiji/_kiji/reload");
        request.Headers.Connection.Add("Upgrade");
        request.Headers.Upgrade.ParseAdd("websocket");
        request.Headers.Add("Sec-WebSocket-Version", "13");
        request.Headers.Add("Sec-WebSocket-Key", "dGhlIHNhbXBsZSBub25jZQ==");
        if (origin is not null) { request.Headers.Add("Origin", origin); }
        if (reboundHost) { request.Headers.Host = "attacker.example"; }

        using var response = await served.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);

        Assert.Equal(reboundHost ? HttpStatusCode.BadRequest : HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Serve_LiveReloadAcceptsSameOriginBrowsers(bool localhost)
    {
        await using var served = await ServeAsync(site: TestArticleContents.CreateSiteInfoWithBasePath());
        var page = new UriBuilder(served.Address) { Host = localhost ? "localhost" : served.Address.Host };
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Origin", page.Uri.GetLeftPart(UriPartial.Authority));
        socket.Options.SetRequestHeader("Host", page.Uri.Authority);
        await socket.ConnectAsync(served.ReloadAddress, timeout.Token);

        Assert.Equal(WebSocketState.Open, socket.State);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", timeout.Token);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Serve_AllowedHostsCanBeConfigured(bool commandLine)
    {
        await File.WriteAllTextAsync(Path.Combine(_testDir, "appsettings.Development.json"), """
            { "AllowedHosts": "dev.example" }
            """);
        var host = commandLine ? "cli.example" : "dev.example";
        string[] args = commandLine ? [.. TestUrls.EphemeralPort, "--AllowedHosts", host] : TestUrls.EphemeralPort;
        await using var served = await ServeAsync(serverArgs: args);
        var page = new UriBuilder(served.Address) { Host = host }.Uri;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var socket = new ClientWebSocket();
        socket.Options.SetRequestHeader("Host", page.Authority);
        socket.Options.SetRequestHeader("Origin", page.GetLeftPart(UriPartial.Authority));
        await socket.ConnectAsync(served.ReloadAddress, timeout.Token);

        Assert.Equal(WebSocketState.Open, socket.State);
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", timeout.Token);
    }

    [Fact]
    public async Task Serve_AssetDiscoveryServesNewFiles()
    {
        await using var served = await ServeAsync();
        await File.WriteAllTextAsync(Path.Combine(_staticDir, "new.css"), "body{}");
        Assert.Equal("body{}", await served.Client.GetStringAsync("/new.css"));
    }

    [Fact]
    public async Task Serve_AssetLookupFollowsAddedAndDeletedFiles()
    {
        await using var served = await ServeAsync(site: TestArticleContents.CreateSiteInfoWithBasePath(), configureAssets: static builder =>
        {
            builder.Services.AddSingleton(new ContentRenderLog());
            builder.AddPageParameters<AssetPage>(static _ => [new { Kind = "assets", Path = "new logo.svg" }]);
        });
        const string page = "/kiji/assets/assets/";
        const string unknown = "href=\"new logo.svg\"";
        Assert.Contains(unknown, await served.Client.GetStringAsync(page), StringComparison.Ordinal);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var socket = await served.ConnectReloadAsync(timeout.Token);

        var logo = Path.Combine(_staticDir, "new logo.svg");
        await File.WriteAllTextAsync(logo, "<svg/>", timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(_staticDir, "case.css"), "", timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(_staticDir, "CASE.css"), "", timeout.Token);
        await socket.ReceiveAsync(new byte[64], timeout.Token);
        Assert.Contains("href=\"/kiji/new%20logo.svg\"", await served.Client.GetStringAsync(page), StringComparison.Ordinal);
        Assert.Equal("<svg/>", await served.Client.GetStringAsync("/kiji/new%20logo.svg"));

        await DeleteOnceSentAsync(logo, timeout.Token);
        await socket.ReceiveAsync(new byte[64], timeout.Token);
        Assert.Contains(unknown, await served.Client.GetStringAsync(page), StringComparison.Ordinal);
    }

    private static async Task DeleteOnceSentAsync(string path, CancellationToken token)
    {
        while (true)
        {
            try
            {
                File.Delete(path);
                return;
            }
            catch (IOException) when (!token.IsCancellationRequested)
            {
                await Task.Delay(10, CancellationToken.None);
            }
        }
    }

    [Fact]
    public async Task Serve_WithoutAssetManifest_Throws()
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => ServeAsync(
            configureAssets: static builder => File.Delete(builder.GetSitePaths().AssetManifestBasePath! + ".staticwebassets.runtime.json")));
        Assert.Contains("is missing", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_WithEmptyAssetManifest_ServesPagesWithoutWatchingAssets()
    {
        using var logs = new StringWriter();
        await using var served = await ServeAsync(logs, configureAssets: static builder => TestSiteAssets.WriteManifest(
            builder.GetSitePaths().AssetManifestBasePath! + ".staticwebassets.runtime.json", [], []));
        var html = await served.Client.GetStringAsync("/");
        Assert.Contains("<title>Home - zzzkan.me</title>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Watching static assets.", logs.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_ReplacedContentDirectoryStillReceivesChanges()
    {
        await using var served = await ServeAsync();
        var page = "/blog/hello-world/";
        await served.Client.GetStringAsync(page);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var socket = await served.ConnectReloadAsync(timeout.Token);
        Directory.Move(_contentsDir, Path.Combine(_testDir, "old-content"));
        Directory.CreateDirectory(_contentsDir);
        await File.WriteAllTextAsync(Path.Combine(_contentsDir, "hello-world.md"), "---\ntitle: Replacement content\n---\n", timeout.Token);
        await socket.ReceiveAsync(new byte[64], timeout.Token);
        Assert.Contains("<h1>Replacement content</h1>", await served.Client.GetStringAsync(page), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_StaticChangeBroadcastsReloadWithoutInvalidatingContent()
    {
        await File.WriteAllTextAsync(Path.Combine(_staticDir, "site.css"), "body { color: black; }");

        using var logs = new StatusLog();
        await using var served = await ServeAsync(logs);
        var page = "/blog/hello-world/";
        await served.Client.GetStringAsync(page);
        var loads = _contentLoads;
        using var socket = await served.ConnectReloadAsync(CancellationToken.None);

        await File.WriteAllTextAsync(Path.Combine(_staticDir, "site.css"), "body { color: red; }");

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var buffer = new byte[64];
        var result = await socket.ReceiveAsync(buffer, timeout.Token);
        Assert.Equal("reload", Encoding.UTF8.GetString(buffer, 0, result.Count));

        await served.Client.GetStringAsync(page);
        Assert.Equal(loads, _contentLoads);
        Assert.Contains("color: red", await served.Client.GetStringAsync("/site.css"), StringComparison.Ordinal);

        var output = await logs.WaitForAsync("Reloaded 1 browser client(s).", timeout.Token);
        Assert.Contains(output.Split('\n'), line => line.Contains("Static asset ", StringComparison.Ordinal)
            && line.Contains("site.css", StringComparison.Ordinal));
        Assert.Contains("Reloaded 1 browser client(s).", output, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_CollocatedAssetsIgnoreRazorAndScopedCssSources()
    {
        var components = Path.Combine(_testDir, "Components");
        Directory.CreateDirectory(components);
        var script = Path.Combine(components, "Card.razor.js");
        await File.WriteAllTextAsync(script, "original");
        using var logs = new StringWriter();
        await using var served = await ServeAsync(logs, configureAssets: builder =>
            TestSiteAssets.WriteManifest(builder.GetSitePaths().AssetManifestBasePath + ".staticwebassets.runtime.json",
                [new(script, "Components/Card.razor.js")], [components]));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var socket = await served.ConnectReloadAsync(timeout.Token);
        var buffer = new byte[64];
        var reload = socket.ReceiveAsync(new ArraySegment<byte>(buffer), timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(components, "Card.razor"), "<p>changed</p>", timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(components, "Card.razor.css"), "p { color: red; }", timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(components, "unregistered.js"), "not served", timeout.Token);
        await Task.Delay(750, timeout.Token);
        Assert.False(reload.IsCompleted, logs.ToString());

        var temporary = Path.Combine(components, "save.tmp");
        await File.WriteAllTextAsync(temporary, "updated", timeout.Token);
        File.Move(temporary, script, overwrite: true);
        var received = await reload;
        Assert.Equal("reload", Encoding.UTF8.GetString(buffer, 0, received.Count));
        Assert.Equal("updated", await served.Client.GetStringAsync("/Components/Card.razor.js"));
        Assert.DoesNotContain("Card.razor.css", logs.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("unregistered.js", logs.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_WithBasePath_ServesUnderThePrefixAndRejectsOutsideIt()
    {
        using var logs = new StringWriter();
        await using var served = await ServeAsync(logs, TestArticleContents.CreateSiteInfoWithBasePath());

        var home = await served.Client.GetAsync("/kiji/");
        Assert.Equal(HttpStatusCode.OK, home.StatusCode);
        Assert.Contains(
            "<title>Home - zzzkan.me</title>",
            await home.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);

        var script = await served.Client.GetStringAsync("/kiji/_kiji/livereload.js");
        Assert.Contains("WebSocket", script, StringComparison.Ordinal);
        Assert.Contains("/kiji/_kiji/livereload.js", await home.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var prefix = await served.Client.GetAsync("/kiji");
        Assert.Equal(HttpStatusCode.Found, prefix.StatusCode);
        Assert.Equal("/kiji/", prefix.Headers.Location!.OriginalString);

        var queried = await served.Client.GetStringAsync("/kiji/blog/hello-world/?preview=1");
        Assert.Contains("href=\"https://example.com/kiji/blog/hello-world/\"", queried, StringComparison.Ordinal);
        using var missing = await served.Client.GetAsync("/kiji/missing/?preview=1");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains("href=\"https://example.com/kiji/404.html\"", await missing.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var post = await served.Client.GetAsync("/kiji/blog/hello-world/");
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        Assert.Contains(
            "<h1>Hello World</h1>",
            await post.Content.ReadAsStringAsync(),
            StringComparison.Ordinal);

        Assert.Equal(
            HttpStatusCode.Found,
            (await served.Client.GetAsync("/kiji/blog/hello-world")).StatusCode);

        var root = await served.Client.GetAsync("/");
        Assert.Equal(HttpStatusCode.NotFound, root.StatusCode);
        Assert.Null(root.Headers.Location);

        var rootWithUntrustedQuery = await served.Client.GetAsync("/?//evil.example");
        Assert.Equal(HttpStatusCode.NotFound, rootWithUntrustedQuery.StatusCode);
        Assert.Null(rootWithUntrustedQuery.Headers.Location);

        await File.WriteAllTextAsync(Path.Combine(_staticDir, "site.css"), "body{}");
        Assert.Equal(
            HttpStatusCode.OK,
            (await served.Client.GetAsync("/kiji/site.css")).StatusCode);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await served.Client.GetAsync("/blog/hello-world/")).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await served.Client.GetAsync("/site.css")).StatusCode);

        Assert.Contains(
            $"Dev server started at {new Uri(served.Address, "/kiji/")}",
            logs.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_ExceptionPageForNonHtmlRequestStaysPlainText()
    {
        await File.WriteAllTextAsync(Path.Combine(_contentsDir, "broken.md"), "---\ntitle: [unclosed\n---\n");
        await using var served = await ServeAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/");
        request.Headers.Accept.ParseAdd("application/json");
        using var response = await served.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        var text = await response.Content.ReadAsStringAsync();
        Assert.Contains("broken.md", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_ExceptionPageKeepsLiveReloadUnderTheBasePath()
    {
        await File.WriteAllTextAsync(Path.Combine(_contentsDir, "broken.md"), "---\ntitle: [unclosed\n---\n");
        await using var served = await ServeAsync(site: TestArticleContents.CreateSiteInfoWithBasePath());
        using var request = new HttpRequestMessage(HttpMethod.Get, "/kiji/");
        request.Headers.Accept.ParseAdd("text/html");
        using var response = await served.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("broken.md", html, StringComparison.Ordinal);
        Assert.Contains("<script src=\"/kiji/_kiji/livereload.js\" defer></script>", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_ExceptionPageNamesThePageAndKeepsItsException()
    {
        await using var served = await ServeAsync(configureAssets: static builder => builder.AddPageParameters<NavigationTestPage>(static _ =>
            [new { Id = "summer", Navigate = (Action<NavigationManager>)(static _ => throw new KeyNotFoundException("missing-author")) }]));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/navigation/summer/");
        request.Headers.Accept.ParseAdd("text/html");
        using var response = await served.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var html = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("Page '/navigation/summer/'", html, StringComparison.Ordinal);
        Assert.Contains("KeyNotFoundException: missing-author", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Serve_WebHostUsesTheSiteEnvironmentAndLogging()
    {
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(Path.Combine(_testDir, "site")),
            runtimeMetadata: null, hostConfiguration: TestSiteFactory.HostConfiguration(("DOTNET_ENVIRONMENT", "Staging")));
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
        var logs = new RecordingLoggerProvider();
        builder.Logging.AddProvider(logs);
        builder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Information);
        _app = builder.BuildSite();
        await using var served = await _app.ServeAsync(reporter: new DevServerStatusReporter(TextWriter.Null, useEmoji: false));
        Assert.Equal("Staging", served.Web.Environment.EnvironmentName);
        Assert.Equal(builder.Environment.ContentRootPath, served.Web.Environment.ContentRootPath);

        using var response = await served.Client.GetAsync("/missing/");

        Assert.Contains(logs.Entries, static entry => entry.Category == "Microsoft.AspNetCore.Hosting.Diagnostics"
            && entry.Message.StartsWith("Request starting", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Serve_MultipleMarkdownRoots_ReloadsAfterEditsAndRootReplacement(bool absolute)
    {
        var inputs = Path.Combine(_testDir, "inputs");
        var posts = Path.Combine(inputs, "posts");
        var notes = Path.Combine(inputs, "notes");
        Directory.CreateDirectory(posts);
        Directory.CreateDirectory(notes);
        await File.WriteAllTextAsync(Path.Combine(posts, "post.md"), "---\ntitle: Post\n---\n\nOriginal body");
        await File.WriteAllTextAsync(Path.Combine(notes, "note.md"), "---\ntitle: Original note\n---\n");
        var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(Path.Combine(_testDir, "site")), outputPath: null);
        builder.UseSiteInfo(TestArticleContents.CreateSiteInfoWithBasePath());
        string SourcePath(string path)
        {
            return absolute ? path : Path.GetRelativePath(builder.GetSitePaths().ProjectDirectory, path);
        }
        builder.AddMarkdownContent<FrontMatter>(options => options.Directory = SourcePath(posts));
        builder.AddMarkdownContent<FrontMatter, ScopedNote>(ScopedNote.Create,
            options => options.Directory = SourcePath(notes));
        builder.AddPageParameters<MarkdownPostTestPage>(TestArticleContents.MarkdownPages);
        builder.Services.AddSingleton(new ContentRenderLog());
        builder.AddPageParameters<ScopedNotesIndexPage>(_ => [new { Kind = "all" }]);
        _app = builder.BuildSite();
        using var logs = new StringWriter();
        await using var served = await _app.ServeAsync(reporter: new DevServerStatusReporter(logs, useEmoji: false));
        var postPage = "/kiji/md/post/";
        var notePage = "/kiji/notes/all/";
        Assert.Contains("Original body", await served.Client.GetStringAsync(postPage), StringComparison.Ordinal);
        Assert.Contains("Original note", await served.Client.GetStringAsync(notePage), StringComparison.Ordinal);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var socket = await served.ConnectReloadAsync(timeout.Token);
        var reload = socket.ReceiveAsync(new ArraySegment<byte>(new byte[64]), timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(inputs, "ignored.md"), "unregistered sibling", timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(_contentsDir, "ignored.md"), "unused convention", timeout.Token);
        await Task.Delay(750, timeout.Token);
        Assert.False(reload.IsCompleted, logs.ToString());

        await File.WriteAllTextAsync(Path.Combine(posts, "post.md"), "---\ntitle: Post\n---\n\nEdited body", timeout.Token);
        await reload;
        Assert.Contains("Edited body", await served.Client.GetStringAsync(postPage), StringComparison.Ordinal);

        await File.WriteAllTextAsync(Path.Combine(notes, "note.md"), "---\ntitle: Edited note\n---\n", timeout.Token);
        await socket.ReceiveAsync(new byte[64], timeout.Token);
        Assert.Contains("Edited note", await served.Client.GetStringAsync(notePage), StringComparison.Ordinal);

        Directory.Move(posts, Path.Combine(inputs, "old-posts"));
        Directory.Move(notes, Path.Combine(inputs, "old-notes"));
        Directory.CreateDirectory(posts);
        Directory.CreateDirectory(notes);
        await File.WriteAllTextAsync(Path.Combine(posts, "post.md"), "---\ntitle: Post\n---\n\nReplacement body", timeout.Token);
        await File.WriteAllTextAsync(Path.Combine(notes, "note.md"), "---\ntitle: Replacement note\n---\n", timeout.Token);
        await socket.ReceiveAsync(new byte[64], timeout.Token);
        Assert.Contains("Replacement body", await served.Client.GetStringAsync(postPage), StringComparison.Ordinal);
        Assert.Contains("Replacement note", await served.Client.GetStringAsync(notePage), StringComparison.Ordinal);

        await File.WriteAllTextAsync(Path.Combine(posts, "post.md"), "---\ntitle: Post\n---\n\nSubsequent edit", timeout.Token);
        await socket.ReceiveAsync(new byte[64], timeout.Token);
        Assert.Contains("Subsequent edit", await served.Client.GetStringAsync(postPage), StringComparison.Ordinal);
    }

    private async Task<ServedSite> ServeAsync(
        TextWriter? logs = null,
        SiteInfo? site = null,
        string? additionalSlug = null,
        Action<HostApplicationBuilder>? configureAssets = null,
        string[]? serverArgs = null)
    {
        await File.WriteAllTextAsync(Path.Combine(_contentsDir, "hello-world.md"), "---\ntitle: Hello World\n---\n");

        var builder = TestSiteFactory.CreateSite(_testDir, _staticDir, outputPath: null);
        if (site is not null) { builder.UseSiteInfo(site); }
        configureAssets?.Invoke(builder);

        var contentsDir = _contentsDir;
        builder.AddMarkdownContent<FrontMatter, Post>(content =>
            {
                Interlocked.Increment(ref _contentLoads);
                return new Post(Path.GetFileNameWithoutExtension(content.Id), content.FrontMatter.Title!, "desc",
                    new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), "Testing");
            }, options => options.Directory = contentsDir);

        TestArticleContents.MapSite(builder);
        if (additionalSlug is not null)
        {
            builder.AddPageParameters<Kiji.Tests.TestSite.Pages.PostPage>(_ => [new { Slug = additionalSlug, ContentKey = "hello-world.md" }]);
        }
        _app = builder.BuildSite();

        return await _app.ServeAsync(serverArgs, new DevServerStatusReporter(logs ?? TextWriter.Null, useEmoji: true));
    }
}

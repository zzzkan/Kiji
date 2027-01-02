using Kiji.Generation;
using Kiji.Images;
using Kiji.Paths;
using Kiji.Rendering;
using Kiji.Routing;
using Kiji.StaticAssets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kiji.Hosting;

internal sealed class DevServer(SiteEngine app, ResolvedSitePaths options, DevServerStatusReporter reporter) : IAsyncDisposable
{
    private const string DefaultUrl = "http://127.0.0.1:8080";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<DevServer, byte> ActiveServers = new();

    private readonly LiveReloadHub _hub = new();
    private readonly Lock _snapshotLock = new();
    private SiteSnapshot? _snapshot;
    private WebApplication? _webApplication;
    private SourceWatcher? _sources;
    private Task _warmupTask = Task.CompletedTask;
    private Task _diagnosticsRelay = Task.CompletedTask;
    private SharedRenderLifetime? _sharedRenders;
    private bool _disposed;
    private Task _refreshTask = Task.CompletedTask;
    private CancellationTokenSource? _serverStopping;
    private Action? _refreshAssets;
    private readonly string _imageOutput = options.ImagesDirectory;
    private readonly HashSet<string> _retiredImages = new(StringComparer.Ordinal);

    [System.Diagnostics.CodeAnalysis.SuppressMessage("ApiDesign", "RS0030", Justification = "The dev server's watch-style status lines go to the console, as dotnet watch's own do.")]
    internal static async Task<(DevServer DevServer, WebApplication WebApplication)> StartAsync(
        SiteEngine app, ResolvedSitePaths options, string[] args, CancellationToken cancellationToken,
        DevServerStatusReporter? reporter = null, TextWriter? statusOutput = null, bool? isOutputRedirected = null)
    {
        _ = app.SiteInfo;
        OutputPathValidator.ValidateInputs(options.OutputDirectory, app.ContentRoots);

        var environment = app.ServiceProvider.GetRequiredService<IHostEnvironment>();
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
        {
            Args = args,
            EnvironmentName = environment.EnvironmentName,
            ContentRootPath = environment.ContentRootPath,
        });
        var server = new DevServer(app, options, reporter ?? DevServerStatusReporter.Create(
            builder.Configuration, statusOutput ?? Console.Out,
            isOutputRedirected ?? (statusOutput is not null || Console.IsOutputRedirected)));
        try
        {
            return (server, await server.StartAsync(builder, cancellationToken));
        }
        catch
        {
            await server.DisposeAsync();
            throw;
        }
    }

    private async Task<WebApplication> StartAsync(WebApplicationBuilder builder, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(options.OutputDirectory);
        if (Directory.Exists(_imageOutput))
        {
            foreach (var directory in Directory.EnumerateDirectories(_imageOutput))
            {
                foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                { _retiredImages.Add(file); }
            }
            CollectRetiredImages();
        }
        ImageArtifactProcessor.ClearWork(options.ImageWorkDirectory);
        builder.Configuration.Sources.Insert(0, new MemoryConfigurationSource
        {
            InitialData = [new("AllowedHosts", "localhost;127.0.0.1;[::1]")],
        });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(app.ServiceProvider.GetRequiredService<ILoggerFactory>());
        builder.Configuration["ReloadStaticAssetsAtRuntime"] = "true";
        builder.Configuration["DisableStaticAssetNotFoundRuntimeFallback"] = "true";
        builder.Configuration["EnableStaticAssetsDevelopmentCaching"] = "false";
        builder.Configuration["EnableStaticAssetsDevelopmentIntegrity"] = "false";
        var pathBase = PathString.FromUriComponent(app.SiteInfo.BaseUrl.AbsolutePath.TrimEnd('/'));
        builder.Services.AddSingleton<Microsoft.AspNetCore.Diagnostics.IDeveloperPageExceptionFilter>(
            new LiveReloadExceptionPageFilter(pathBase));

        if (string.IsNullOrEmpty(builder.Configuration["urls"]))
        {
            builder.WebHost.UseUrls(DefaultUrl);
        }

        var web = builder.Build();
        _webApplication = web;
        _serverStopping = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, web.Lifetime.ApplicationStopping);
        _sharedRenders = new SharedRenderLifetime(_serverStopping.Token);

        web.UseSiteBasePath(pathBase);
        web.UseRouting();
        web.UseWebSockets();
        LiveReloadScript.Map(web, _hub);

        var assets = options.AssetManifestPath is null ? null
            : StaticAssetManifest.Load(options.AssetManifestPath, options.AssetEndpointsPath, app.SiteInfo.BaseUrl, includeIntegrity: false);
        app.UseAssetResources(assets?.Resources ?? AssetResources.Empty);
        List<WatchedPath> inputs = [];
        if (assets?.ContentRoots.Length > 0)
        {
            builder.Environment.WebRootFileProvider = new NullFileProvider();
            builder.Configuration[WebHostDefaults.StaticWebAssetsKey] = options.AssetManifestPath;
            StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);
            if (builder.Environment.WebRootFileProvider is NullFileProvider)
            {
                throw new InvalidOperationException($"Static asset manifest '{options.AssetManifestPath}' could not be loaded. Rebuild the site.");
            }
            if (options.AssetEndpointsPath is not null && File.Exists(options.AssetEndpointsPath))
            {
                var sources = assets.Assets.ToDictionary(static asset => asset.Target, static asset => asset.Source, StringComparer.OrdinalIgnoreCase);
                web.Use((context, next) => StaticAssetRequestHandler.HandleAsync(context, next, sources));
                web.MapStaticAssets(options.AssetEndpointsPath);
            }
            var files = builder.Environment.WebRootFileProvider;
            ServeFiles(web, files);
            _refreshAssets = () => app.UseAssetResources(assets.Resources.WithFiles(ServedFiles.Enumerate(files)
                .Except(assets.Assets.Select(static asset => asset.Target), StringComparer.OrdinalIgnoreCase)));
            _refreshAssets();
            foreach (var root in assets.ContentRoots.Distinct(PathContainment.Comparer))
            {
                var filter = new StaticAssetWatchFilter(root, assets);
                inputs.Add(new WatchedPath(root, filter.AffectsAsset));
            }
        }

        ServeFiles(web, new PhysicalFileProvider(options.OutputDirectory));

        web.Use(async (context, next) =>
        {
            if (context.GetEndpoint() is null)
            {
                await HandlePageAsync(context);
            }
            else
            {
                await next(context);
            }
        });

        inputs.AddRange(app.ContentRoots.Select(static root => new WatchedPath(root)));
        _sources = new SourceWatcher(inputs, reporter, OnSourcesChanged);
        _sources.Start();

        await web.StartAsync(cancellationToken);
        ActiveServers.TryAdd(this, 0);
        _diagnosticsRelay = WatchDiagnosticsRelay.RunAsync(
            web.Configuration[WatchDiagnosticsRelay.ProviderKey],
            web.Configuration[WatchDiagnosticsRelay.EndpointKey],
            web.Configuration[WatchDiagnosticsRelay.ServerKeyKey],
            diagnostics => _hub.ReportDiagnosticsAsync(diagnostics, CancellationToken.None),
            _serverStopping.Token);
        reporter.DevServerStarted(
            new Uri(new Uri(web.Urls.First()), app.SiteInfo.BaseUrl.AbsolutePath),
            app.ContentRoots,
            assets?.ContentRoots.Length > 0);

        _warmupTask = Task.Run(() =>
        {
            try
            {
                GetSnapshot();
            }
            catch
            {
            }
        }, CancellationToken.None);

        return web;
    }

    private static void ServeFiles(WebApplication web, IFileProvider files)
    {
        web.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = files,
            ServeUnknownFileTypes = true,
            OnPrepareResponse = static context => context.Context.Response.Headers.CacheControl = "no-store",
        });
    }

    internal static Task NotifyCodeUpdated()
    {
        return Task.WhenAll(ActiveServers.Keys.Select(static server => server.ReloadAfterCodeUpdateAsync()));
    }

    internal async Task ReloadAfterCodeUpdateAsync()
    {
        lock (_snapshotLock)
        {
            if (_disposed) { return; }
            QueueContentRefresh(app.InvalidateContentAfterCodeUpdate);
        }
        await _refreshTask;

        var reloadedClients = await _hub.BroadcastReloadAsync(CancellationToken.None);
        reporter.CodeUpdated(reloadedClients);
    }

    public async ValueTask DisposeAsync()
    {
        ActiveServers.TryRemove(this, out _);
        lock (_snapshotLock)
        {
            if (_disposed) { return; }
            _disposed = true;
        }

        if (_serverStopping is not null) { await _serverStopping.CancelAsync(); }
        await _refreshTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        if (_sources is not null) { await _sources.DisposeAsync(); }

        if (_webApplication is not null)
        {
            await _webApplication.StopAsync();
        }
        if (_sharedRenders is not null) { await _sharedRenders.DisposeAsync(); }
        if (_webApplication is not null) { await _webApplication.DisposeAsync(); }

        await _warmupTask;
        await _diagnosticsRelay;
        _serverStopping?.Dispose();
    }

    internal async Task HandlePageAsync(HttpContext context)
    {
        try
        {
            while (true)
            {
                Task refresh;
                Task<string>? render = null;
                SharedRenderLifetime? lifetime = null;
                Rendering.PageRenderRequest? page = null;
                string? redirect = null;
                var status = StatusCodes.Status200OK;
                lock (_snapshotLock)
                {
                    if (_disposed || _serverStopping!.IsCancellationRequested)
                    {
                        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                        return;
                    }
                    refresh = _refreshTask;
                    if (refresh.IsCompletedSuccessfully)
                    {
                        var snapshot = GetSnapshot();
                        var path = context.Request.Path.Value ?? "/";
                        if (!snapshot.PagesByRoute.TryGetValue(path, out page))
                        {
                            if (!path.EndsWith('/') && snapshot.PagesByRoute.TryGetValue(path + "/", out var slashPage))
                            {
                                redirect = context.Request.PathBase.Add(PathString.FromUriComponent(slashPage.RoutePath)).ToUriComponent()
                                    + context.Request.QueryString;
                            }
                            else
                            {
                                status = StatusCodes.Status404NotFound;
                                snapshot.PagesByRoute.TryGetValue(StaticPageDefinition.NotFoundRoutePath, out page);
                            }
                        }
                        if (redirect is null && page is null) { context.Response.StatusCode = status; return; }
                        if (redirect is null)
                        {
                            lifetime = _sharedRenders!;
                            render = lifetime.RunAsync(async token =>
                            {
                                await Task.Yield();
                                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, token);
                                return await app.RenderPageAsync(page!, cancellation.Token, lifetime);
                            });
                        }
                    }
                }
                if (redirect is not null)
                {
                    await Results.LocalRedirect(redirect).ExecuteAsync(context);
                    return;
                }
                if (render is null) { await refresh.WaitAsync(context.RequestAborted); continue; }
                string html;
                try { html = await render; }
                catch (OperationCanceledException) when (lifetime!.IsStopping
                    && !context.RequestAborted.IsCancellationRequested && !_serverStopping!.IsCancellationRequested)
                {
                    continue;
                }
                context.Response.StatusCode = status;
                context.Response.ContentType = "text/html; charset=utf-8";
                context.Response.Headers.CacheControl = "no-store";
                await context.Response.WriteAsync(LiveReloadScript.Inject(html, context.Request.PathBase), context.RequestAborted);
                return;
            }
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested || _serverStopping!.IsCancellationRequested)
        {
            if (!context.Response.HasStarted) { context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable; }
        }
    }

    private SiteSnapshot GetSnapshot()
    {
        lock (_snapshotLock)
        {
            return _snapshot ??= app.CreateSnapshot();
        }
    }

    private void OnSourcesChanged(List<WatchedChange> changes)
    {
        lock (_snapshotLock)
        {
            if (_disposed) { return; }
            _refreshAssets?.Invoke();
            if (changes.Exists(static change => change.Source is WatchedPathSource.Content)) { QueueContentRefresh(app.InvalidateContent); }
        }
        _ = ReportReloadAsync(changes);
    }

    private void QueueContentRefresh(Action invalidateContent)
    {
        var previous = _refreshTask;
        _refreshTask = Task.Run(async () =>
        {
            await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            await _sharedRenders!.DisposeAsync();
            lock (_snapshotLock)
            {
                if (_disposed) { return; }
                foreach (var path in _sharedRenders.Outputs) { _retiredImages.Add(path); }
                invalidateContent();
                _snapshot = null;
                _sharedRenders = new SharedRenderLifetime(_serverStopping!.Token);
            }
            CollectRetiredImages();
            _sources!.RefreshLinkedWatchers();
        });
    }

    private void CollectRetiredImages()
    {
        foreach (var path in _retiredImages.ToArray())
        {
            try
            {
                File.Delete(path);
                var directory = Path.GetDirectoryName(path);
                while (directory is not null && directory != _imageOutput && Directory.Exists(directory)
                    && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                    directory = Path.GetDirectoryName(directory);
                }
                _retiredImages.Remove(path);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }
    }

    private async Task ReportReloadAsync(List<WatchedChange> changes)
    {
        await _refreshTask;
        var reloadedClients = await _hub.BroadcastReloadAsync(CancellationToken.None);
        reporter.ChangesDetected(changes, reloadedClients);
    }
}

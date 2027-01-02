using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using Kiji.Components;
using Kiji.Definition;
using Kiji.Diagnostics;
using Kiji.Generation;
using Kiji.Images;
using Kiji.Incremental;
using Kiji.Paths;
using Kiji.Rendering;
using Kiji.Routing;
using Kiji.StaticAssets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Kiji.Hosting;

internal sealed class SiteEngine(IServiceProvider services, SiteExecutionPaths paths, ResolvedSitePaths options,
    StaticSiteOptions siteOptions, ContentRuntime runtime, IHostEnvironment environment, IConfiguration configuration)
{
    private readonly ContentRuntime _runtime = runtime;
    private readonly IHostEnvironment _environment = environment;
    private readonly IConfiguration _configuration = configuration;
    private readonly SiteArtifactRegistration[] _artifacts = [.. services.GetServices<SiteArtifactRegistration>()];
    private readonly Assembly[] _codeAssemblies =
        [.. siteOptions.PageAssemblies, .. services.GetRequiredService<KijiServiceProviderStamp>().Assemblies];
    private readonly Type? _defaultLayoutType = siteOptions.DefaultLayoutType;
    private readonly ResolvedSitePaths _options = options;
    private readonly PublishJitProfile? _jitProfile = services.GetService<PublishJitProfile>();
    private readonly ComponentRenderer _renderer = new(services);
    private readonly SiteSnapshotFactory _snapshots = new(services, siteOptions);
    private readonly PublishedFiles _publishedFiles = new(runtime.Dependencies);
    private AssetResources _assetResources = AssetResources.Empty;

    internal SiteInfo SiteInfo => ServiceProvider.GetRequiredService<SiteInfo>();
    internal SiteExecutionPaths Paths { get; } = paths;
    internal string[] ContentRoots { get; } = services.GetRequiredService<ContentPath>().Roots;
    internal IServiceProvider ServiceProvider { get; } = services;
    private ILogger BuildLogger => field ??= ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(BuildLoggerExtensions.CategoryName);

    internal async Task PublishAsync(CancellationToken cancellationToken = default)
    {
        BuildLogger.PublishingEnvironment(_environment.EnvironmentName);

        await using var cacheLease = await CacheLease.AcquireAsync(Paths.ResolveCachePath(), cancellationToken);
        var options = _options;
        ImageArtifactProcessor.ClearWork(options.ImageWorkDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        var codeIdentity = Task.Run(() => CodeIdentity.Collect(_codeAssemblies), CancellationToken.None);
        var runtimeInputs = Task.Run(() => RuntimeInputs.Collect(options.RuntimeConfigPath), CancellationToken.None);
        var cache = new BuildCache(Paths.ResolveCachePath(), options.ImageWorkDirectory);
        var previousManifest = Task.Run(() => cache.LoadManifest(cancellationToken), CancellationToken.None);
        var baseUrl = SiteInfo.BaseUrl;
        var assetsLoaded = Task.Run(() =>
        {
            var manifest = options.AssetManifestPath is null ? new StaticAssetManifest { Assets = [] }
                : StaticAssetManifest.Load(options.AssetManifestPath, options.AssetEndpointsPath, baseUrl);
            OutputPathValidator.Validate(options, manifest, Paths.ProjectDirectory, Paths.ResolveKijiPath(), ContentRoots);
            return manifest;
        }, CancellationToken.None);
        InvalidateContent();

        var stopwatch = Stopwatch.StartNew();
        var phases = new BuildPhaseTimer();
        SiteSnapshot snapshot;
        try
        {
            snapshot = CreateSnapshot();
        }
        catch
        {
            await assetsLoaded;
            throw;
        }
        var assetManifest = await assetsLoaded;
        UseAssetResources(assetManifest.Resources);
        var assets = assetManifest.Assets;

        var reservedPaths = ReservePageAndStaticFilePaths(options, snapshot, assets);
        var artifactPaths = ReserveArtifactPaths(options, reservedPaths);
        _publishedFiles.Replace(reservedPaths.Keys.Select(path =>
            Path.GetRelativePath(options.OutputDirectory, path).Replace(Path.DirectorySeparatorChar, '/')));
        phases.Mark(BuildPhaseTimer.Snapshot);

        var site = SiteInfo;
        var imageProcessor = ServiceProvider.GetRequiredService<IImageProcessor>();
        var oldManifest = await previousManifest;
        var outputTree = OutputTree.Open(options, oldManifest, reservedPaths, BuildLogger);
        var planner = new IncrementalBuildPlanner(
            Paths.ProjectDirectory,
            options.ImageCacheDirectory,
            outputTree,
            cache,
            site,
            _environment.EnvironmentName,
            _configuration,
            _runtime,
            imageProcessor,
            assetManifest.Resources,
            ServiceProvider.GetRequiredService<ContentPath>());
        phases.Mark(BuildPhaseTimer.Clean);

        var artifactContext = _artifacts.Length == 0 ? null : CreateOutputContext(snapshot);
        using var artifactCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var pagesRendered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var independentArtifacts = WriteArtifactsAsync(artifactPaths, artifactContext, independentOfPages: true,
            pagesRendered.Task, artifactCancellation.Token);

        IReadOnlyList<string> codeDependencies;
        IncrementalBuildPlan plan;
        IReadOnlyList<string> staticFiles;
        IReadOnlyList<RenderedPage> rendered;
        var recorders = new ConcurrentDictionary<string, BuildDependencyRecorder>(StringComparer.OrdinalIgnoreCase);
        try
        {
            codeDependencies = await codeIdentity;
            plan = await planner.CreatePlanAsync(snapshot.Pages, codeDependencies, await runtimeInputs, oldManifest, cancellationToken);
            phases.Mark(BuildPhaseTimer.Plan);

            staticFiles = await outputTree.SyncStaticFilesAsync(assets);
            phases.Mark(BuildPhaseTimer.Static);

            rendered = await StaticSiteGenerator.RenderPagesAsync(
                outputTree,
                plan.PagesToRender,
                (request, output, ct) =>
                {
                    var recorder = recorders.GetOrAdd(request.OutputRelativePath, static _ => new BuildDependencyRecorder());
                    return RenderPageAsync(request, output, recorder, ct);
                },
                plan.PreviousPages,
                BuildLogger,
                cancellationToken);
            phases.Mark(BuildPhaseTimer.Render);
            _jitProfile?.Stop(PublishJitProfile.CodeIdentity(codeDependencies), rendered.Count, publishCompleted: false);
        }
        catch
        {
            await artifactCancellation.CancelAsync();
            pagesRendered.SetCanceled(artifactCancellation.Token);
            try { await independentArtifacts; }
            catch (Exception) when (artifactCancellation.IsCancellationRequested) { }
            throw;
        }

        pagesRendered.SetResult();
        var verification = recorders.IsEmpty ? Task.CompletedTask : Task.Run(
            () => IncrementalBuildPlanner.VerifyInputs(recorders.Values), cancellationToken);
        var entries = Task.Run(() =>
        {
            var renderedEntries = new BuildManifestPage[rendered.Count];
            Parallel.For(0, rendered.Count, index =>
            {
                var page = rendered[index];
                renderedEntries[index] = planner.CreatePageEntry(page, recorders[page.Request.OutputRelativePath]);
            });
            return renderedEntries;
        }, CancellationToken.None);
        try
        {
            await independentArtifacts;
            await WriteArtifactsAsync(artifactPaths, artifactContext, independentOfPages: false, pagesRendered.Task, cancellationToken);
        }
        catch
        {
            await Task.WhenAll(entries, verification).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }
        IReadOnlyList<string> artifacts = [.. artifactPaths.Select(path => Path.GetRelativePath(options.OutputDirectory, path))];
        phases.Mark(BuildPhaseTimer.Artifacts);

        BuildManifest manifest;
        bool stampsChanged;
        try
        {
            var renderedEntries = await entries;
            var pageEntries = new List<BuildManifestPage>(plan.CarriedPages.Count + rendered.Count);
            pageEntries.AddRange(plan.CarriedPages);
            pageEntries.AddRange(renderedEntries);
            pageEntries.Sort(static (left, right) => StringComparer.OrdinalIgnoreCase.Compare(
                left.OutputRelativePath, right.OutputRelativePath));

            phases.Mark(BuildPhaseTimer.Entries);

            manifest = new BuildManifest
            {
                SchemaVersion = BuildManifest.CurrentSchemaVersion,
                OptionsHash = plan.OptionsHash,
                CodeDependencies = codeDependencies,
                OutputDirectoryHash = outputTree.Identity,
                Pages = pageEntries,
                StaticFiles = staticFiles,
                Artifacts = artifacts,
            };

            stampsChanged = outputTree.Reconcile(manifest);
        }
        finally { await verification; }
        phases.Mark(BuildPhaseTimer.Reconcile);

        cache.SaveManifest(manifest, oldManifest, stampsChanged, outputTree.Root, cancellationToken);
        if (_jitProfile is not null)
        {
            _jitProfile.Stop(PublishJitProfile.CodeIdentity(codeDependencies), rendered.Count, publishCompleted: true);
            await _jitProfile.SaveAsync(Paths.ResolveKijiPath());
        }
        phases.Mark(BuildPhaseTimer.Manifest);

        var written = rendered.Count(static page => page.Written);
        BuildLogger.PagesGenerated(written, plan.CarriedPages.Count, rendered.Count - written, stopwatch.ElapsedMilliseconds);
    }

    internal async Task<string> RenderPageAsync(PageRenderRequest request, CancellationToken cancellationToken,
        SharedRenderLifetime? sharedRenders = null)
    {
        using var output = new StringWriter();
        await RenderPageAsync(request, output, dependencies: null, cancellationToken, sharedRenders);
        return output.ToString();
    }

    internal void InvalidateContent() => _runtime.Invalidate();

    internal void InvalidateContentAfterCodeUpdate() => _runtime.InvalidateAfterCodeUpdate();

    internal SiteSnapshot CreateSnapshot() => _snapshots.Create();

    private async Task RenderPageAsync(
        PageRenderRequest request,
        TextWriter output,
        BuildDependencyRecorder? dependencies,
        CancellationToken cancellationToken,
        SharedRenderLifetime? sharedRenders = null)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            if (dependencies is not null)
            {
                foreach (var value in request.Parameters.Values)
                {
                    if (value is not null && _runtime.ResolveItem(value) is { } identity)
                    {
                        dependencies.AddValue(identity.DependencyKey, identity.Digest);
                    }
                }
            }

            PageRenderContext.SetCurrent(new PageRenderContext
            {
                RoutePath = request.RoutePath,
                Dependencies = dependencies,
                PublishedFiles = _publishedFiles,
                CancellationToken = cancellationToken,
                SharedRenders = sharedRenders,
                Assets = _assetResources,
            });
            await _renderer.RenderComponentToAsync<KijiRoot>(output, CreateRootParameters(request));
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw new InvalidOperationException(
                $"Page '{request.RoutePath}' ('{request.ComponentType.FullName}') cannot be rendered.", exception);
        }
        finally
        {
            PageRenderContext.SetCurrent(null);
        }
    }

    internal void UseAssetResources(AssetResources resources) => _assetResources = resources;

    private Dictionary<string, object?> CreateRootParameters(PageRenderRequest request)
    {
        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [nameof(KijiRoot.PageType)] = request.ComponentType,
            [nameof(KijiRoot.PageParameters)] = request.Parameters,
            [nameof(KijiRoot.DefaultLayout)] = _defaultLayoutType,
        };
    }

    private SiteOutputContext CreateOutputContext(SiteSnapshot snapshot)
    {
        return new SiteOutputContext(
            SiteInfo,
            [.. snapshot.Pages
                .Where(static page => !string.Equals(page.OutputRelativePath, StaticPageDefinition.NotFoundOutputPath, StringComparison.OrdinalIgnoreCase))
                .Select(static page => new SitePageInfo(page.RoutePath.TrimStart('/'), page.OutputRelativePath))],
            ServiceProvider);
    }

    private string[] ReserveArtifactPaths(ResolvedSitePaths options, Dictionary<string, string> reservedPaths)
    {
        if (options.ServiceWorkerAssetsManifest is { } manifest)
        {
            Reserve(manifest, "ServiceWorkerAssetsManifest", "the ServiceWorkerAssetsManifest output path");
        }
        if (options.ServiceWorkerPath is { } worker)
        {
            Reserve(worker, "ServiceWorker script", "the ServiceWorker script output path");
        }

        var paths = new string[_artifacts.Length];
        for (var i = 0; i < _artifacts.Length; i++)
        {
            paths[i] = Reserve(_artifacts[i].OutputRelativePath, "Artifact output path", "another artifact output path");
        }
        return paths;

        string Reserve(string relativePath, string description, string owner)
        {
            var fullPath = PathContainment.ResolveUnderRoot(options.OutputDirectory, relativePath, description);
            if (!reservedPaths.TryAdd(fullPath, owner))
            {
                throw new InvalidOperationException($"{description} '{relativePath}' collides with {reservedPaths[fullPath]}.");
            }
            return fullPath;
        }
    }

    private async Task WriteArtifactsAsync(string[] paths, SiteOutputContext? context, bool independentOfPages,
        Task pagesRendered, CancellationToken cancellationToken)
    {
        for (var i = 0; i < _artifacts.Length; i++)
        {
            var artifact = _artifacts[i];
            if (artifact.IndependentOfPages != independentOfPages)
            {
                continue;
            }

            if (independentOfPages)
            {
                await Task.Yield();
            }

            var fullPath = paths[i];
            await artifact.WriteFileAsync(fullPath, context!, pagesRendered, cancellationToken);
            BuildLogger.ArtifactGenerated(fullPath);
        }
    }

    private static Dictionary<string, string> ReservePageAndStaticFilePaths(ResolvedSitePaths options, SiteSnapshot snapshot, IReadOnlyList<StaticAsset> assets)
    {
        var reservedPaths = snapshot.Pages.ToDictionary(
            page => PathContainment.ResolveUnderRoot(
                options.OutputDirectory,
                page.OutputRelativePath,
                "Page output path"),
            static _ => "a generated page output path",
            StringComparer.OrdinalIgnoreCase);

        foreach (var file in assets)
        {
            var relativePath = file.Target;
            var outputPath = PathContainment.ResolveUnderRoot(
                options.OutputDirectory,
                relativePath,
                "Static file output path");
            if (!reservedPaths.TryAdd(outputPath, "a static file output path"))
            {
                throw new InvalidOperationException(
                    $"Static file '{relativePath}' collides with a generated page output path. Rename the static file or change the page route.");
            }
        }

        return reservedPaths;
    }
}

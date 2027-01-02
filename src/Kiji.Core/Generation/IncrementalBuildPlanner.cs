using System.Collections.Concurrent;
using System.Text;
using Kiji.Images;
using Kiji.Incremental;
using Kiji.Paths;
using Kiji.Rendering;
using Microsoft.Extensions.Configuration;

namespace Kiji.Generation;

internal sealed class IncrementalBuildPlanner(
    string rootPath,
    string? imageCacheDirectory,
    OutputTree output,
    BuildCache cache,
    SiteInfo site,
    string environmentName,
    IConfiguration configuration,
    ContentRuntime content,
    IImageProcessor imageProcessor,
    AssetResources assets,
    ContentPath contentPaths)
{
    private readonly string _rootPath = PathContainment.Normalize(rootPath);
    private readonly ConcurrentDictionary<(string Path, string Hash), Lazy<bool>> _restoredImages = new();
    private readonly ConcurrentDictionary<string, Lazy<BuildManifestOutput>> _imageOutputs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<string>> _imageSources = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<string>> _fileFingerprints = new(StringComparer.Ordinal);

    internal async Task<IncrementalBuildPlan> CreatePlanAsync(
        IReadOnlyList<PageRenderRequest> pages,
        IReadOnlyList<string> codeDependencies,
        string runtimeInputs,
        BuildManifest? oldManifest,
        CancellationToken cancellationToken)
    {
        var optionsHash = ComputeOptionsHash(runtimeInputs);

        var previousPages = (oldManifest?.Pages ?? []).ToDictionary(
            static page => page.OutputRelativePath,
            StringComparer.OrdinalIgnoreCase);

        if (oldManifest is null
            || !CodeIdentity.IsComplete(codeDependencies)
            || oldManifest.OptionsHash != optionsHash
            || !oldManifest.CodeDependencies.SequenceEqual(codeDependencies, StringComparer.Ordinal))
        {
            return new IncrementalBuildPlan(pages, [], previousPages, optionsHash);
        }

        cache.LoadHtml(oldManifest);

        var carried = new BuildManifestPage?[pages.Count];
        await Parallel.ForEachAsync(Enumerable.Range(0, pages.Count), cancellationToken, async (index, ct) =>
        {
            var request = pages[index];
            carried[index] = previousPages.TryGetValue(request.OutputRelativePath, out var oldPage)
                && await CanSkipAsync(request, oldPage, ct)
                    ? oldPage
                    : null;
        });

        var pagesToRender = new List<PageRenderRequest>();
        var carriedPages = new List<BuildManifestPage>();
        for (var i = 0; i < carried.Length; i++)
        {
            if (carried[i] is { } page) { carriedPages.Add(page); }
            else { pagesToRender.Add(pages[i]); }
        }

        return new IncrementalBuildPlan(pagesToRender, carriedPages, previousPages, optionsHash);
    }

    private async Task<bool> CanSkipAsync(PageRenderRequest request, BuildManifestPage oldPage, CancellationToken cancellationToken)
    {
        var parametersHash = BuildFingerprint.HashParameters(request.ComponentType, request.Parameters, content.ResolveItem);
        if (parametersHash is null || oldPage.ParametersHash != parametersHash || oldPage.RoutePath != request.RoutePath)
        {
            return false;
        }

        foreach (var dependency in oldPage.Dependencies)
        {
            switch (dependency.Kind)
            {
                case BuildManifestDependency.FileKind:
                    var dependencyPath = ResolveDependencyPath(dependency.Key);
                    if (!string.Equals(HashFileCached(dependencyPath), dependency.Fingerprint, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    break;

                case BuildManifestDependency.ValueKind:
                    if (content.Dependencies.Resolve(dependency.Key) is not { } value || BuildFingerprint.HashText(value) != dependency.Fingerprint) { return false; }
                    break;

                case BuildManifestDependency.AssetsKind:
                    if (dependency.Fingerprint != assets.Fingerprint) { return false; }
                    break;

                default:
                    return false;
            }
        }

        foreach (var image in oldPage.ImageRequests)
        {
            try
            {
                _ = ResolveImageSource(image.Source);
            }
            catch (Exception exception) when (exception is InvalidOperationException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                throw new InvalidOperationException($"{DescribeImage(image)} cannot be resolved. {exception.Message}", exception);
            }
        }
        if (!oldPage.AdditionalOutputs.All(RestoreImageOutput))
        {
            foreach (var image in oldPage.ImageRequests)
            {
                try
                {
                    await ImageArtifactProcessor.ProcessAsync(imageProcessor, ResolveImageSource(image.Source),
                        Path.Combine(output.Root, image.OutputDirectory), imageCacheDirectory, cache.WorkDirectory, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    throw new InvalidOperationException($"{DescribeImage(image)} cannot be processed. {exception.Message}", exception);
                }
            }
            if (!oldPage.AdditionalOutputs.All(image =>
                HashFileCached(Path.Combine(output.Root, image.RelativePath)) == image.Hash))
            {
                return false;
            }
        }
        if (oldPage.Html is not { } html || BuildFingerprint.HashBytes(html.Span) != oldPage.OutputHash)
        {
            return false;
        }
        var outputPath = Path.Combine(output.Root, oldPage.OutputRelativePath);
        if (!output.StampMatches(outputPath, oldPage.Stamp)
            && (output.Created || !BuildFingerprint.FileEquals(outputPath, html.Span)))
        {
            AtomicFile.Write(outputPath, html.Span);
        }
        return true;

        string DescribeImage(BuildManifestImage image)
        {
            var markdown = string.Join(", ", oldPage.Dependencies.Where(dependency => dependency.Kind == BuildManifestDependency.FileKind
                && dependency.Key.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).Select(dependency => dependency.Key));
            return $"Image source '{image.Source}' used by page '{request.RoutePath}' (Markdown: {markdown})";
        }
    }

    private string ResolveImageSource(string source) => _imageSources.GetOrAdd(source, source => new Lazy<string>(() =>
        contentPaths.ResolveFile(ResolveDependencyPath(source)))).Value;

    private bool RestoreImageOutput(BuildManifestOutput image)
    {
        var restored = _restoredImages.GetOrAdd((image.RelativePath, image.Hash), _ => new Lazy<bool>(() =>
        {
            var path = Path.Combine(output.Root, image.RelativePath);
            return output.StampMatches(path, image.Stamp) || cache.Artifacts.Restore(image.Hash, path);
        })).Value;
        if (!restored) { _restoredImages.TryRemove((image.RelativePath, image.Hash), out _); }
        return restored;
    }

    internal BuildManifestPage CreatePageEntry(RenderedPage page, BuildDependencyRecorder recorder)
    {
        var request = page.Request;
        var dependencies = new List<BuildManifestDependency>();

        foreach (var (file, recorded) in recorder.FileInputs.OrderBy(static entry => entry.Key, StringComparer.Ordinal))
        {
            var key = ContentPath.GetRelativePath(_rootPath, file);
            if (key is null) { recorder.DisableCache(); }
            dependencies.Add(new BuildManifestDependency(
                BuildManifestDependency.FileKind,
                key ?? "untracked-external-file",
                recorded));
        }

        dependencies.AddRange(recorder.Values);
        if (recorder.AssetsFingerprint is { } assetsFingerprint)
        {
            dependencies.Add(new BuildManifestDependency(BuildManifestDependency.AssetsKind, "", assetsFingerprint));
        }
        var additionalOutputs = recorder.AdditionalOutputs.Select(path =>
            _imageOutputs.GetOrAdd(path, path => new Lazy<BuildManifestOutput>(() => new BuildManifestOutput(
                output.Relative(path), cache.Artifacts.Store(path)))).Value).ToArray();
        var parametersHash = recorder.Cacheable
            ? BuildFingerprint.HashParameters(request.ComponentType, request.Parameters, content.ResolveItem) : null;
        return new BuildManifestPage(
            request.OutputRelativePath,
            request.RoutePath,
            parametersHash,
            page.OutputHash,
            dependencies,
            additionalOutputs)
        {
            Html = page.Html,
            Stamp = page.Stamp,
            Images = recorder.Images,
            ImageRequests = parametersHash is null ? [] : [.. recorder.ImageRequests.Select(image => new BuildManifestImage(
                ContentPath.GetRelativePath(_rootPath, image.Source)!, output.Relative(image.OutputDirectory)))],
        };
    }

    internal static void VerifyInputs(IEnumerable<BuildDependencyRecorder> recorders)
    {
        var inputs = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var recorder in recorders)
        {
            foreach (var (path, digest) in recorder.FileInputs)
            {
                if (inputs.TryGetValue(path, out var previous) && previous != digest)
                {
                    throw new IOException("An input changed during rendering: " + path);
                }
                inputs[path] = digest;
            }
        }
        var files = new string[inputs.Count];
        inputs.Keys.CopyTo(files, 0);
        Parallel.For(0, files.Length, index =>
        {
            var expected = inputs[files[index]];
            if (expected != BuildFingerprint.Missing && BuildFingerprint.HashFile(files[index]) != expected)
            {
                throw new IOException("An input changed during the build: " + files[index]);
            }
        });
    }

    private string ComputeOptionsHash(string runtimeInputs)
    {
        var builder = new StringBuilder();
        foreach (var value in new[] { site.BaseUrl.AbsoluteUri, site.Name, site.Description,
            site.Language, site.Author, environmentName, runtimeInputs })
        {
            BuildFingerprint.AppendPart(builder, value);
        }

        foreach (var (key, value) in configuration.AsEnumerable()
            .Where(static pair => !IsDiagnosticsKey(pair.Key))
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            BuildFingerprint.AppendPart(builder, key);
            BuildFingerprint.AppendPart(builder, value);
        }

        return BuildFingerprint.HashText(builder.ToString());
    }

    private static bool IsDiagnosticsKey(string key) => IsSection(key, "Logging") || IsSection(key, "Metrics");

    private static bool IsSection(string key, string section) =>
        key.StartsWith(section, StringComparison.OrdinalIgnoreCase)
        && (key.Length == section.Length || key[section.Length] == ConfigurationPath.KeyDelimiter[0]);

    private string HashFileCached(string path)
    {
        return _fileFingerprints.GetOrAdd(
            Path.GetFullPath(path),
            static (fullPath, files) => new Lazy<string>(
                () => files.GetSnapshotHash(fullPath) ?? BuildFingerprint.HashFile(fullPath),
                LazyThreadSafetyMode.ExecutionAndPublication),
            content.Files).Value;
    }

    private string ResolveDependencyPath(string key)
    {
        return Path.Combine(_rootPath, key.Replace('/', Path.DirectorySeparatorChar));
    }
}

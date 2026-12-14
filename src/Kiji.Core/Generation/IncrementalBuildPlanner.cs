using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Kiji.Diagnostics;
using Kiji.Images;
using Kiji.Incremental;
using Kiji.Paths;
using Kiji.Rendering;
using Kiji.StaticAssets;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kiji.Generation;

internal sealed class IncrementalBuildPlanner(
    ResolvedSitePaths options,
    string rootPath,
    string cacheDirectory,
    SiteInfo site,
    string environmentName,
    IConfiguration configuration,
    ContentFileRegistry? hashRegistry = null,
    DependencyCatalog? catalog = null,
    IImageProcessor? imageProcessor = null,
    AssetResources? assets = null,
    ILogger? logger = null,
    Func<object, ContentItemIdentity?>? resolveContentItem = null,
    ContentPath? contentPaths = null)
{
    private const string OutputMarker = ".kiji-output";
    private readonly ILogger _logger = logger ?? NullLogger.Instance;
    private readonly ArtifactCache _cache = new(cacheDirectory);
    private readonly string _rootPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
    private readonly string _manifestPath = Path.Combine(cacheDirectory, "manifest.json");
    private readonly string _outputDirectoryHash = OutputDirectoryHash(options.OutputDirectory);
    private bool _stampsChanged;
    internal bool OutputStampsValid { get; private set; }

    internal bool OutputDirectoryCreated { get; private set; }
    private readonly ConcurrentDictionary<(string Path, string Hash), Lazy<bool>> _restoredImages = new();
    private readonly ConcurrentDictionary<string, Lazy<BuildManifestOutput>> _imageOutputs = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<string>> _imageSources = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<string>> _fileFingerprints = new(StringComparer.Ordinal);

    internal void PrepareOutput(BuildManifest? previous, IEnumerable<string> plannedPaths)
    {
        var output = new DirectoryInfo(PathContainment.Normalize(options.OutputDirectory));
        var marker = new DirectoryInfo(Path.Combine(output.FullName, OutputMarker));
        if (plannedPaths.Any(path => PathContainment.Contains(marker.FullName, path)))
        {
            throw new InvalidOperationException($"Kiji reserves '{OutputMarker}' in the output directory. Choose another output path.");
        }

        OutputDirectoryCreated = !output.Exists;
        if (output.Exists)
        {
            if (IsLink(output)) { throw Unverified(); }
            if (marker.Exists)
            {
                if (IsLink(marker) || marker.EnumerateFileSystemInfos().Any()) { throw Unverified(); }
                return;
            }
            if (output.EnumerateFileSystemInfos().Any() && !MatchesPreviousOutput(output, previous)) { throw Unverified(); }
        }
        marker.Create();

        InvalidOperationException Unverified()
        {
            return new InvalidOperationException($"Output directory '{output.FullName}' is not empty and Kiji could not verify its contents. Choose an empty output directory.");
        }
    }

    private bool MatchesPreviousOutput(DirectoryInfo output, BuildManifest? previous)
    {
        if (previous is null || previous.OutputDirectoryHash != _outputDirectoryHash || previous.Pages.Count == 0) { return false; }

        var expected = CollectOutputRelativePaths(previous);
        var derived = ReadDerivedOutputs(expected, updateList: false);
        foreach (var entry in output.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            if (IsLink(entry)) { return false; }
            if (entry is DirectoryInfo) { continue; }
            var path = Path.GetRelativePath(output.FullName, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
            if (derived.Paths.TryGetValue(path, out var derivedPath))
            {
                if (entry.LastWriteTimeUtc > derived.Listed || !MatchesOutputSpelling(output.FullName, path, derivedPath)) { return false; }
                derived.Paths.Remove(path);
                continue;
            }
            if (!expected.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(path, out var spelling, out var page)
                || !MatchesOutputSpelling(output.FullName, path, spelling)
                || (page is not null && BuildFingerprint.HashFile(entry.FullName) != page.OutputHash)) { return false; }
            expected.Remove(path);
        }
        return expected.Count == 0 && derived.Paths.Count == 0
            && previous.Pages.SelectMany(page => page.AdditionalOutputs).All(image =>
                BuildFingerprint.HashFile(Path.Combine(output.FullName, image.RelativePath)) == image.Hash);
    }

    internal async Task<IncrementalBuildPlan> CreatePlanAsync(
        IReadOnlyList<PageRenderRequest> pages,
        IEnumerable<Assembly> assemblies,
        BuildManifest? oldManifest,
        CancellationToken cancellationToken)
    {
        var optionsHash = ComputeOptionsHash();
        var codeDependencies = CodeIdentity.Collect(assemblies);

        OutputStampsValid = oldManifest?.OutputDirectoryHash == _outputDirectoryHash;
        if (OutputDirectoryCreated && oldManifest is not null)
        {
            foreach (var page in oldManifest.Pages)
            {
                page.Stamp = null;
                foreach (var output in page.AdditionalOutputs) { output.Stamp = null; }
            }
        }

        if (oldManifest is null
            || codeDependencies.Any(static input => input.EndsWith(":unavailable", StringComparison.Ordinal))
            || oldManifest.OptionsHash != optionsHash
            || !oldManifest.CodeDependencies.SequenceEqual(codeDependencies, StringComparer.Ordinal))
        {
            return new IncrementalBuildPlan(pages, [], oldManifest, optionsHash, codeDependencies);
        }

        var oldPages = oldManifest.Pages.ToDictionary(
            static page => page.OutputRelativePath,
            StringComparer.OrdinalIgnoreCase);

        LoadHtml(oldManifest);

        var decisions = new (PageRenderRequest? Render, BuildManifestPage? Carried)[pages.Count];
        var outputDirectoryExists = !OutputDirectoryCreated;
        await Parallel.ForEachAsync(Enumerable.Range(0, pages.Count), cancellationToken, async (index, ct) =>
        {
            var request = pages[index];
            decisions[index] = oldPages.TryGetValue(request.OutputRelativePath, out var oldPage)
                && await CanSkipAsync(request, oldPage, outputDirectoryExists, ct)
                    ? (null, oldPage)
                    : (request, null);
        });

        var pagesToRender = new List<PageRenderRequest>();
        var carriedPages = new List<BuildManifestPage>();
        foreach (var (render, carried) in decisions)
        {
            if (render is not null)
            {
                pagesToRender.Add(render);
            }
            else
            {
                carriedPages.Add(carried!);
            }
        }

        return new IncrementalBuildPlan(pagesToRender, carriedPages, oldManifest, optionsHash, codeDependencies);
    }

    private async Task<bool> CanSkipAsync(PageRenderRequest request, BuildManifestPage oldPage, bool outputDirectoryExists, CancellationToken cancellationToken)
    {
        var parametersHash = BuildFingerprint.HashParameters(request.ComponentType, request.Parameters, resolveContentItem);
        if (parametersHash is null || oldPage.ParametersHash is null
            || !string.Equals(oldPage.RoutePath, request.RoutePath, StringComparison.Ordinal)
            || !string.Equals(oldPage.ParametersHash, parametersHash, StringComparison.Ordinal))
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

                case "value":
                    if (catalog?.Resolve(dependency.Key) is not { } value || BuildFingerprint.HashText(value) != dependency.Fingerprint) { return false; }
                    break;

                case "assets":
                    if (dependency.Fingerprint != (assets ?? AssetResources.Empty).Fingerprint) { return false; }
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
                var markdown = string.Join(", ", oldPage.Dependencies.Where(dependency => dependency.Kind == BuildManifestDependency.FileKind
                    && dependency.Key.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).Select(dependency => dependency.Key));
                throw new InvalidOperationException($"Image source '{image.Source}' used by page '{request.RoutePath}' (Markdown: {markdown}) cannot be resolved. {exception.Message}", exception);
            }
        }
        if (!oldPage.AdditionalOutputs.All(RestoreImageOutput))
        {
            if (imageProcessor is null) { return false; }
            foreach (var image in oldPage.ImageRequests)
            {
                await ImageArtifactProcessor.ProcessAsync(imageProcessor, ResolveImageSource(image.Source),
                    Path.Combine(options.OutputDirectory, image.OutputDirectory), options.ImageCacheDirectory, Path.Combine(cacheDirectory, "work"), cancellationToken);
            }
            if (!oldPage.AdditionalOutputs.All(output =>
                HashFileCached(Path.Combine(options.OutputDirectory, output.RelativePath)) == output.Hash))
            {
                return false;
            }
        }
        if (oldPage.Html is not { } html || BuildFingerprint.HashBytes(html.Span) != oldPage.OutputHash)
        {
            return false;
        }
        var outputPath = Path.Combine(options.OutputDirectory, oldPage.OutputRelativePath);
        var stamp = outputDirectoryExists ? OutputStamp.Read(outputPath) : null;
        if (!(OutputStampsValid && stamp is not null && stamp == oldPage.Stamp)
            && (!outputDirectoryExists || !BuildFingerprint.FileEquals(outputPath, html.Span)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);
            File.WriteAllBytes(outputPath, html.Span);
        }
        return true;
    }

    private string ResolveImageSource(string source) => _imageSources.GetOrAdd(source, source => new Lazy<string>(() =>
        contentPaths?.ResolveFile(ResolveDependencyPath(source)) ?? ResolveDependencyPath(source))).Value;

    private bool RestoreImageOutput(BuildManifestOutput output)
    {
        var restored = _restoredImages.GetOrAdd((output.RelativePath, output.Hash), _ => new Lazy<bool>(() =>
        {
            var path = Path.Combine(options.OutputDirectory, output.RelativePath);
            return (OutputStampsValid && output.Stamp is { } stamp && OutputStamp.Read(path) == stamp)
                || _cache.Restore(output.Hash, path);
        })).Value;
        if (!restored) { _restoredImages.TryRemove((output.RelativePath, output.Hash), out _); }
        return restored;
    }

    internal BuildManifestPage CreatePageEntry(
        PageRenderRequest request,
        string outputHash,
        BuildDependencyRecorder recorder,
        byte[] html,
        OutputStamp? stamp = null)
    {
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
            dependencies.Add(new BuildManifestDependency("assets", "", assetsFingerprint));
        }
        var additionalOutputs = recorder.AdditionalOutputs.Select(path =>
            _imageOutputs.GetOrAdd(path, path => new Lazy<BuildManifestOutput>(() => new BuildManifestOutput(
                Path.GetRelativePath(options.OutputDirectory, path).Replace(Path.DirectorySeparatorChar, '/'),
                _cache.Store(path)))).Value).ToArray();
        var parametersHash = recorder.Cacheable
            ? BuildFingerprint.HashParameters(request.ComponentType, request.Parameters, resolveContentItem) : null;
        return new BuildManifestPage(
            request.OutputRelativePath,
            request.RoutePath,
            parametersHash,
            outputHash,
            dependencies,
            additionalOutputs)
        {
            Html = html,
            Stamp = stamp,
            Images = recorder.Images,
            ImageRequests = parametersHash is null ? [] : [.. recorder.ImageRequests.Select(image => new BuildManifestImage(
                ToDependencyKey(image.Source), Path.GetRelativePath(options.OutputDirectory, image.OutputDirectory).Replace(Path.DirectorySeparatorChar, '/')))],
        };
    }

    internal async Task<IReadOnlyList<string>> SyncStaticFilesAsync(IReadOnlyList<StaticAsset> files)
    {
        var entries = new string[files.Count];
        var copied = 0;

        await Parallel.ForEachAsync(
            Enumerable.Range(0, files.Count),
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount },
            (index, _) =>
            {
                var source = files[index];
                var relativePath = source.Target.Replace('/', Path.DirectorySeparatorChar);
                var destinationPath = PathContainment.ResolveUnderRoot(options.OutputDirectory, relativePath, "Static asset path");
                entries[index] = relativePath;

                if (!File.Exists(source.Source))
                {
                    throw new FileNotFoundException("A static asset is missing. Rebuild the site to refresh its asset manifest.", source.Source);
                }

                var outputHash = BuildFingerprint.HashFile(destinationPath);
                var inputHash = source.ExpectedHash is not null || outputHash != BuildFingerprint.Missing
                    ? BuildFingerprint.HashFile(source.Source) : null;
                if (source.ExpectedHash is not null && source.ExpectedHash != inputHash)
                {
                    throw new IOException($"Static asset '{source.Source}' changed after the SDK computed its URL. Rebuild the site before publishing.");
                }
                if (outputHash != BuildFingerprint.Missing && outputHash == inputHash)
                {
                    return ValueTask.CompletedTask;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
                File.Copy(source.Source, destinationPath, overwrite: true);
                if (source.ExpectedHash is not null && BuildFingerprint.HashFile(destinationPath) != source.ExpectedHash)
                {
                    throw new IOException($"Static asset '{source.Source}' changed while being copied. Rebuild the site before publishing.");
                }
                File.SetLastWriteTimeUtc(destinationPath, DateTime.UtcNow);
                Interlocked.Increment(ref copied);

                return ValueTask.CompletedTask;
            });

        if (files.Count > 0)
        {
            _logger.StaticFilesSynced(copied, files.Count - copied);
        }

        return entries;
    }

    private static string OutputDirectoryHash(string path)
    {
        var identity = Path.GetFullPath(path);
        for (var directory = new DirectoryInfo(identity); directory is not null; directory = directory.Parent)
        {
            if (directory.LinkTarget is not null && directory.ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                identity += $"\0{directory.FullName}\0{target.FullName}";
            }
        }
        return BuildFingerprint.HashText(identity);
    }

    internal void RemoveBlockingOutputs(BuildManifest? previous, IReadOnlyDictionary<string, string> planned)
    {
        if (previous is null || OutputDirectoryCreated) { return; }

        var root = PathContainment.Normalize(options.OutputDirectory);
        var owned = previous.OutputDirectoryHash == _outputDirectoryHash
            ? CollectOutputRelativePaths(previous) : new Dictionary<string, BuildManifestPage?>(StringComparer.OrdinalIgnoreCase);
        var files = new HashSet<string>(StringComparer.Ordinal);
        var directories = new List<DirectoryInfo>();
        foreach (var path in planned.Keys)
        {
            var relative = Relative(path);
            if (owned.ContainsKey(relative) && File.Exists(path)) { continue; }

            var current = root;
            foreach (var segment in relative.Split('/'))
            {
                current = Path.Combine(current, segment);
                if (!Path.Exists(current)) { break; }
                var attributes = File.GetAttributes(current);
                if (segment.Equals(".git", StringComparison.OrdinalIgnoreCase))
                {
                    throw OutputPathValidator.CreateContainsGitException(root, Relative(current));
                }
                if (attributes.HasFlag(FileAttributes.ReparsePoint))
                {
                    throw LinkWhereSiteWrites(root, Relative(current));
                }
                if (current == path)
                {
                    if (attributes.HasFlag(FileAttributes.Directory)) { CollectDirectory(new DirectoryInfo(current)); }
                    break;
                }
                if (!attributes.HasFlag(FileAttributes.Directory))
                {
                    if (planned.ContainsKey(current)) { throw CannotReplace(current); }
                    CollectFile(current);
                    break;
                }
            }
        }

        foreach (var file in files) { File.Delete(file); }
        foreach (var directory in directories) { directory.Delete(); }

        string Relative(string path)
        {
            return Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
        }

        void CollectFile(string path)
        {
            var relative = Relative(path);
            if (!owned.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(relative, out var spelling, out _)
                || !MatchesOutputSpelling(root, relative, spelling)) { throw CannotReplace(path); }
            files.Add(path);
        }

        void CollectDirectory(DirectoryInfo directory)
        {
            var count = files.Count;
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                if (entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) || entry.Attributes.HasFlag(FileAttributes.ReparsePoint)
                    || planned.ContainsKey(entry.FullName)) { throw CannotReplace(entry.FullName); }
                if (entry is DirectoryInfo child) { CollectDirectory(child); }
                else { CollectFile(entry.FullName); }
            }
            if (files.Count == count) { throw CannotReplace(directory.FullName); }
            directories.Add(directory);
        }

        static InvalidOperationException CannotReplace(string path)
        {
            return new InvalidOperationException($"Cannot replace '{path}' with a site output. Move it outside the output directory and publish again.");
        }
    }

    internal void ReconcileOutputs(BuildManifest manifest)
    {
        if (!Directory.Exists(options.OutputDirectory))
        {
            return;
        }

        var expected = CollectOutputRelativePaths(manifest);
        var derived = ReadDerivedOutputs(expected);
        if (OutputDirectoryCreated)
        {
            _stampsChanged = true;
            var imageStamps = new Dictionary<string, OutputStamp?>(StringComparer.OrdinalIgnoreCase);
            foreach (var page in manifest.Pages)
            {
                page.Stamp ??= OutputStamp.Read(Path.Combine(options.OutputDirectory, page.OutputRelativePath));
                foreach (var output in page.AdditionalOutputs)
                {
                    if (!imageStamps.TryGetValue(output.RelativePath, out var imageStamp))
                    {
                        imageStamp = OutputStamp.Read(Path.Combine(options.OutputDirectory, output.RelativePath));
                        imageStamps.Add(output.RelativePath, imageStamp);
                    }
                    output.Stamp = imageStamp;
                }
            }
            return;
        }

        var images = manifest.Pages.SelectMany(page => page.AdditionalOutputs)
            .ToLookup(output => output.RelativePath, StringComparer.OrdinalIgnoreCase);
        var strays = new ConcurrentBag<(string RelativePath, FileSystemInfo Entry)>();

        DirectoryInfo[] directories = [new(options.OutputDirectory)];
        while (directories.Length > 0)
        {
            var children = new ConcurrentBag<DirectoryInfo>();
            Parallel.ForEach(directories, directory =>
            {
                foreach (var entry in directory.EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo child && !IsLink(child)) { children.Add(child); continue; }
                    var relativePath = Path.GetRelativePath(options.OutputDirectory, entry.FullName).Replace(Path.DirectorySeparatorChar, '/');
                    if (expected.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(relativePath, out var expectedPath, out var page)
                        && MatchesOutputSpelling(options.OutputDirectory, relativePath, expectedPath))
                    {
                        if (entry is not FileInfo file) { continue; }
                        var stamp = new OutputStamp(file.Length, file.LastWriteTimeUtc);
                        if (page is not null)
                        {
                            if (page.Stamp != stamp) { _stampsChanged = true; page.Stamp = stamp; }
                        }
                        else
                        {
                            foreach (var image in images[relativePath])
                            {
                                if (image.Stamp != stamp) { _stampsChanged = true; image.Stamp = stamp; }
                            }
                        }
                        continue;
                    }
                    if (derived.Paths.Contains(relativePath) && entry.LastWriteTimeUtc <= derived.Listed) { continue; }

                    strays.Add((relativePath, entry));
                }
            });
            directories = [.. children];
        }

        var root = PathContainment.Normalize(options.OutputDirectory);
        foreach (var (relativePath, entry) in strays)
        {
            var segments = relativePath.Split('/');
            var git = Array.FindIndex(segments, segment => segment.Equals(".git", StringComparison.OrdinalIgnoreCase));
            if (git >= 0)
            {
                throw OutputPathValidator.CreateContainsGitException(root, string.Join('/', segments[..(git + 1)]));
            }
            if (IsLink(entry) && expected.Keys.Any(path => path.StartsWith(relativePath + "/", StringComparison.OrdinalIgnoreCase)))
            {
                throw LinkWhereSiteWrites(root, relativePath);
            }
        }
        Parallel.ForEach(strays, stray => stray.Entry.Delete());

        if (!strays.IsEmpty)
        {
            PruneEmptyDirectories(new DirectoryInfo(options.OutputDirectory), preserveMarker: true);
            _logger.OutputsRemoved(strays.Count);
        }
    }

    private static InvalidOperationException LinkWhereSiteWrites(string root, string relativePath)
    {
        return new InvalidOperationException($"Output directory '{root}' contains a link at '{relativePath}', where the site writes files. Replace the link with a directory.");
    }

    private static bool MatchesOutputSpelling(string root, string actualPath, string expectedPath)
    {
        if (actualPath == expectedPath) { return true; }
        var directory = new DirectoryInfo(root);
        var actual = actualPath.Split('/');
        var expected = expectedPath.Split('/');
        for (var i = 0; i < actual.Length; i++)
        {
            if (actual[i] != expected[i]
                && (!Path.Exists(Path.Combine(directory.FullName, expected[i]))
                    || directory.EnumerateFileSystemInfos().Any(entry => entry.Name == expected[i])))
            {
                return false;
            }
            directory = new DirectoryInfo(Path.Combine(directory.FullName, actual[i]));
        }
        return true;
    }

    private (HashSet<string> Paths, DateTime Listed) ReadDerivedOutputs(Dictionary<string, BuildManifestPage?> expected, bool updateList = true)
    {
        var derived = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (options.DerivedOutputsPath is not { } list || !File.Exists(list)) { return (derived, default); }
        var listed = File.GetLastWriteTimeUtc(list);
        var root = PathContainment.Normalize(options.OutputDirectory);
        var produced = false;
        foreach (var line in File.ReadLines(list))
        {
            if (!Path.IsPathFullyQualified(line)) { continue; }
            var path = PathContainment.Normalize(line);
            if (path.Length <= root.Length || !PathContainment.Contains(root, path)) { continue; }
            var relativePath = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
            if (expected.ContainsKey(relativePath)) { produced = true; }
            else { derived.Add(relativePath); }
        }
        if (produced && updateList)
        {
            File.WriteAllLines(list, derived.Select(relativePath => Path.Join(root, relativePath.Replace('/', Path.DirectorySeparatorChar))));
        }
        return (derived, listed);
    }

    internal void SaveManifest(BuildManifest manifest, BuildManifest? previous, CancellationToken cancellationToken)
    {
        manifest = manifest with { OutputDirectoryHash = _outputDirectoryHash };
        Directory.CreateDirectory(Path.GetDirectoryName(_manifestPath)!);

        cancellationToken.ThrowIfCancellationRequested();
        if (!manifest.IsValid(requireHtmlFile: false)) { throw new InvalidDataException("Invalid or conflicting build outputs."); }
        foreach (var page in manifest.Pages)
        {
            foreach (var output in page.AdditionalOutputs)
            {
                _cache.EnsureStored(output.Hash, Path.Combine(options.OutputDirectory, output.RelativePath));
            }
        }
        if (previous is null || manifest.OptionsHash != previous.OptionsHash
            || !manifest.CodeDependencies.SequenceEqual(previous.CodeDependencies)
            || !manifest.Pages.SequenceEqual(previous.Pages)
            || !manifest.StaticFiles.SequenceEqual(previous.StaticFiles)
            || !manifest.Artifacts.SequenceEqual(previous.Artifacts))
        {
            var htmlFile = "html-" + Guid.NewGuid().ToString("N") + ".bin";
            var htmlPath = Path.Combine(cacheDirectory, htmlFile);
            try
            {
                using (var stream = new FileStream(htmlPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 64 * 1024))
                {
                    foreach (var page in manifest.Pages)
                    {
                        page.HtmlOffset = checked((int)stream.Position);
                        if (page.ParametersHash is null) { page.HtmlLength = 0; continue; }
                        var html = page.Html ?? throw new InvalidDataException("Missing rendered HTML.");
                        page.HtmlLength = html.Length;
                        stream.Write(html.Span);
                    }
                }
                manifest = manifest with { HtmlFile = htmlFile };
                WriteManifest(manifest);
            }
            catch { File.Delete(htmlPath); throw; }
        }
        else
        {
            manifest = manifest with { HtmlFile = previous.HtmlFile };
            if (_stampsChanged || !OutputStampsValid)
            {
                WriteManifest(manifest);
            }
        }
        Collect(manifest);
    }

    private void WriteManifest(BuildManifest manifest)
    {
        var json = new System.Buffers.ArrayBufferWriter<byte>(Math.Max(64 * 1024, manifest.Pages.Count * 1024));
        BuildManifestSerializer.Serialize(json, manifest);
        ArtifactCache.WriteAtomic(_manifestPath, json.WrittenSpan);
    }

    private void Collect(BuildManifest manifest)
    {
        File.Delete(Path.Combine(cacheDirectory, "build-manifest.json"));
        foreach (var path in Directory.EnumerateFiles(cacheDirectory, "html-*.bin"))
        {
            if (Path.GetFileName(path) != manifest.HtmlFile) { File.Delete(path); }
        }
        var work = Path.GetFullPath(Path.Combine(cacheDirectory, "work"));
        var cacheRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cacheDirectory));
        if (work.StartsWith(cacheRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && Directory.Exists(work))
        {
            Directory.Delete(work, recursive: true);
        }
        var records = Path.Combine(cacheDirectory, "image-records");
        var live = manifest.Pages.SelectMany(p => p.Images).ToHashSet(StringComparer.Ordinal);
        if (Directory.Exists(records))
        {
            foreach (var path in Directory.EnumerateFiles(records))
            {
                if (!live.Contains(Path.GetFileNameWithoutExtension(path))) { File.Delete(path); }
            }
        }
        var retiredPages = Path.Combine(cacheRoot, "pages");
        if (Directory.Exists(retiredPages)) { Directory.Delete(retiredPages, recursive: true); }
        _cache.Collect(manifest.Pages.SelectMany(p => p.AdditionalOutputs.Select(o => o.Hash)));
    }

    internal static BuildManifest? LoadManifest(string cacheDirectory, CancellationToken cancellationToken)
    {
        var manifestPath = Path.Combine(cacheDirectory, "manifest.json");
        if (!File.Exists(manifestPath))
        {
            return null;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var manifest = BuildManifestSerializer.Deserialize(File.ReadAllBytes(manifestPath));
            return manifest?.IsValid() == true ? manifest : null;
        }
        catch (JsonException)
        {
            return null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private void LoadHtml(BuildManifest manifest)
    {
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(cacheDirectory, manifest.HtmlFile));
            foreach (var page in manifest.Pages)
            {
                if (page.HtmlOffset >= 0 && page.HtmlLength >= 0 && page.HtmlOffset <= bytes.Length
                    && page.HtmlLength <= bytes.Length - page.HtmlOffset)
                {
                    page.Html = bytes.AsMemory(page.HtmlOffset, page.HtmlLength);
                }
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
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

    private static Dictionary<string, BuildManifestPage?> CollectOutputRelativePaths(BuildManifest manifest)
    {
        var paths = new Dictionary<string, BuildManifestPage?>(StringComparer.OrdinalIgnoreCase);
        foreach (var page in manifest.Pages)
        {
            paths.Add(page.OutputRelativePath.Replace(Path.DirectorySeparatorChar, '/'), page);
            foreach (var additionalOutput in page.AdditionalOutputs)
            {
                paths.TryAdd(additionalOutput.RelativePath.Replace(Path.DirectorySeparatorChar, '/'), null);
            }
        }

        foreach (var staticFile in manifest.StaticFiles)
        {
            paths.TryAdd(staticFile.Replace(Path.DirectorySeparatorChar, '/'), null);
        }

        foreach (var artifact in manifest.Artifacts)
        {
            paths.TryAdd(artifact.Replace(Path.DirectorySeparatorChar, '/'), null);
        }

        return paths;
    }

    private static void PruneEmptyDirectories(DirectoryInfo root, bool preserveMarker = false)
    {
        foreach (var directory in root.EnumerateDirectories())
        {
            if (IsLink(directory) || (preserveMarker && directory.Name.Equals(OutputMarker, StringComparison.OrdinalIgnoreCase))) { continue; }
            PruneEmptyDirectories(directory);
            if (!directory.EnumerateFileSystemInfos().Any())
            {
                directory.Delete();
            }
        }
    }

    private static bool IsLink(FileSystemInfo entry) =>
        entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null;

    private string ComputeOptionsHash()
    {
        var builder = new StringBuilder();
        foreach (var value in new[] { site.BaseUrl.AbsoluteUri, site.Name, site.Description,
            site.Language, site.Author, environmentName })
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
            static (fullPath, registry) => new Lazy<string>(
                () => registry?.GetSnapshotHash(fullPath) ?? BuildFingerprint.HashFile(fullPath),
                LazyThreadSafetyMode.ExecutionAndPublication),
            hashRegistry).Value;
    }

    private string ToDependencyKey(string absolutePath)
    {
        var fullPath = Path.GetFullPath(absolutePath);
        return ContentPath.GetRelativePath(_rootPath, fullPath) ?? fullPath;
    }

    private string ResolveDependencyPath(string key)
    {
        return Path.IsPathFullyQualified(key)
            ? key
            : Path.Combine(_rootPath, key.Replace('/', Path.DirectorySeparatorChar));
    }
}

using System.Collections.Concurrent;
using Kiji.Diagnostics;
using Kiji.Incremental;
using Kiji.Paths;
using Kiji.StaticAssets;
using Microsoft.Extensions.Logging;

namespace Kiji.Generation;

internal sealed class OutputTree
{
    private const string Marker = ".kiji-output";
    private readonly BuildManifest? _previous;
    private readonly string _imagesDirectory;
    private readonly string? _derivedOutputsPath;
    private readonly ILogger _logger;

    private OutputTree(ResolvedSitePaths paths, BuildManifest? previous, ILogger logger)
    {
        Root = PathContainment.Normalize(paths.OutputDirectory);
        Identity = HashIdentity(Path.GetFullPath(paths.OutputDirectory));
        Created = !Directory.Exists(Root);
        _previous = !Created && previous?.OutputDirectoryHash == Identity ? previous : null;
        _imagesDirectory = PathContainment.Normalize(paths.ImagesDirectory);
        _derivedOutputsPath = paths.DerivedOutputsPath;
        _logger = logger;
    }

    internal string Root { get; }

    internal string Identity { get; }

    internal bool Created { get; }

    internal static OutputTree Open(ResolvedSitePaths paths, BuildManifest? previous, IReadOnlyDictionary<string, string> planned, ILogger logger)
    {
        var tree = new OutputTree(paths, previous, logger);
        tree.Claim(planned.Keys);
        if (!tree.Created) { tree.RefuseLinksWhereSiteWrites(planned.Keys); }
        if (previous is null) { return tree; }
        if (!tree.Created)
        {
            tree.RemoveBlockingOutputs(planned);
            return tree;
        }

        foreach (var page in previous.Pages)
        {
            page.Stamp = null;
            foreach (var output in page.AdditionalOutputs) { output.Stamp = null; }
        }
        return tree;
    }

    internal bool StampMatches(string path, OutputStamp? recorded) =>
        _previous is not null && recorded is { } stamp && OutputStamp.Read(path) == stamp;

    internal string Relative(string path) => Path.GetRelativePath(Root, path).Replace(Path.DirectorySeparatorChar, '/');

    private void Claim(IEnumerable<string> plannedPaths)
    {
        var marker = new DirectoryInfo(Path.Combine(Root, Marker));
        if (plannedPaths.Any(path => PathContainment.Contains(marker.FullName, path)))
        {
            throw new InvalidOperationException($"Kiji reserves '{Marker}' in the output directory. Choose another output path.");
        }

        if (!Created)
        {
            var output = new DirectoryInfo(Root);
            if (IsLink(output)) { throw Unverified(); }
            if (marker.Exists)
            {
                if (IsLink(marker) || marker.EnumerateFileSystemInfos().Any()) { throw Unverified(); }
                return;
            }
            if (output.EnumerateFileSystemInfos().Any() && !MatchesPreviousOutput(output)) { throw Unverified(); }
        }
        marker.Create();

        InvalidOperationException Unverified()
        {
            return new InvalidOperationException($"Output directory '{Root}' is not empty and Kiji could not verify its contents. Choose an empty output directory.");
        }
    }

    private bool MatchesPreviousOutput(DirectoryInfo output)
    {
        if (_previous is null || _previous.Pages.Count == 0) { return false; }

        var expected = CollectOutputRelativePaths(_previous);
        var derived = ReadDerivedOutputs(expected);
        foreach (var entry in output.EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
        {
            if (IsLink(entry)) { return false; }
            if (entry is DirectoryInfo) { continue; }
            var path = Relative(entry.FullName);
            if (derived.Paths.TryGetValue(path, out var derivedPath))
            {
                if (entry.LastWriteTimeUtc > derived.Listed || !MatchesOutputSpelling(path, derivedPath)) { return false; }
                derived.Paths.Remove(path);
                continue;
            }
            if (!expected.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(path, out var spelling, out var page)
                || !MatchesOutputSpelling(path, spelling)
                || (page is not null && BuildFingerprint.HashFile(entry.FullName) != page.OutputHash)) { return false; }
            expected.Remove(path);
        }
        return expected.Count == 0 && derived.Paths.Count == 0
            && _previous.Pages.SelectMany(page => page.AdditionalOutputs).All(image =>
                BuildFingerprint.HashFile(Path.Combine(Root, image.RelativePath)) == image.Hash);
    }

    private void RefuseLinksWhereSiteWrites(IEnumerable<string> plannedPaths)
    {
        var verified = new HashSet<string>(StringComparer.Ordinal);
        foreach (var path in plannedPaths.Append(_imagesDirectory))
        {
            var current = Root;
            foreach (var segment in Relative(path).Split('/'))
            {
                current = Path.Combine(current, segment);
                if (verified.Add(current)) { RefuseLink(new DirectoryInfo(current)); }
            }
        }

        var images = new DirectoryInfo(_imagesDirectory);
        if (!images.Exists) { return; }
        foreach (var entry in images.EnumerateFileSystemInfos("*", SearchOption.AllDirectories)) { RefuseLink(entry); }

        void RefuseLink(FileSystemInfo entry)
        {
            if (IsLink(entry)) { throw LinkWhereSiteWrites(Relative(entry.FullName)); }
        }
    }

    private void RemoveBlockingOutputs(IReadOnlyDictionary<string, string> planned)
    {
        var owned = _previous is null
            ? new Dictionary<string, BuildManifestPage?>(StringComparer.OrdinalIgnoreCase) : CollectOutputRelativePaths(_previous);
        var files = new HashSet<string>(StringComparer.Ordinal);
        var directories = new List<DirectoryInfo>();
        foreach (var path in planned.Keys)
        {
            var relative = Relative(path);
            if (owned.ContainsKey(relative) && File.Exists(path)) { continue; }

            var current = Root;
            foreach (var segment in relative.Split('/'))
            {
                current = Path.Combine(current, segment);
                if (!Path.Exists(current)) { break; }
                var attributes = File.GetAttributes(current);
                if (segment.Equals(".git", StringComparison.OrdinalIgnoreCase))
                {
                    throw OutputPathValidator.CreateContainsGitException(Root, Relative(current));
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

        foreach (var file in files) { AtomicFile.Delete(new FileInfo(file)); }
        foreach (var directory in directories) { directory.Delete(); }

        void CollectFile(string path)
        {
            var relative = Relative(path);
            if (!owned.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(relative, out var spelling, out _)
                || !MatchesOutputSpelling(relative, spelling)) { throw CannotReplace(path); }
            files.Add(path);
        }

        void CollectDirectory(DirectoryInfo directory)
        {
            var count = files.Count;
            foreach (var entry in directory.EnumerateFileSystemInfos())
            {
                if (entry.Name.Equals(".git", StringComparison.OrdinalIgnoreCase) || IsLink(entry)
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
                var destinationPath = PathContainment.ResolveUnderRoot(Root, relativePath, "Static asset path");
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
                using var file = new AtomicFile(destinationPath);
                File.Copy(source.Source, file.TemporaryPath);
                File.SetLastWriteTimeUtc(file.TemporaryPath, DateTime.UtcNow);
                new FileInfo(file.TemporaryPath).IsReadOnly = false;
                if (source.ExpectedHash is not null && BuildFingerprint.HashFile(file.TemporaryPath) != source.ExpectedHash)
                {
                    throw new IOException($"Static asset '{source.Source}' changed while being copied. Rebuild the site before publishing.");
                }
                file.Commit();
                Interlocked.Increment(ref copied);

                return ValueTask.CompletedTask;
            });

        if (files.Count > 0)
        {
            _logger.StaticFilesSynced(copied, files.Count - copied);
        }

        return entries;
    }

    internal bool Reconcile(BuildManifest manifest)
    {
        if (!Directory.Exists(Root))
        {
            return false;
        }

        var expected = CollectOutputRelativePaths(manifest);
        var derived = ReadDerivedOutputs(expected);
        if (derived.NowProduced)
        {
            File.WriteAllLines(_derivedOutputsPath!, derived.Paths.Select(relativePath =>
                Path.Join(Root, relativePath.Replace('/', Path.DirectorySeparatorChar))));
        }
        if (Created)
        {
            var imageStamps = new Dictionary<string, OutputStamp?>(StringComparer.OrdinalIgnoreCase);
            foreach (var page in manifest.Pages)
            {
                page.Stamp ??= OutputStamp.Read(Path.Combine(Root, page.OutputRelativePath));
                foreach (var output in page.AdditionalOutputs)
                {
                    if (!imageStamps.TryGetValue(output.RelativePath, out var imageStamp))
                    {
                        imageStamp = OutputStamp.Read(Path.Combine(Root, output.RelativePath));
                        imageStamps.Add(output.RelativePath, imageStamp);
                    }
                    output.Stamp = imageStamp;
                }
            }
            return true;
        }

        var images = manifest.Pages.SelectMany(page => page.AdditionalOutputs)
            .ToLookup(output => output.RelativePath, StringComparer.OrdinalIgnoreCase);
        var strays = new ConcurrentBag<(string RelativePath, FileSystemInfo Entry)>();
        var stampsChanged = false;

        DirectoryInfo[] directories = [new(Root)];
        while (directories.Length > 0)
        {
            var children = new ConcurrentBag<DirectoryInfo>();
            Parallel.ForEach(directories, directory =>
            {
                foreach (var entry in directory.EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo child && !IsLink(child)) { children.Add(child); continue; }
                    var relativePath = Relative(entry.FullName);
                    if (expected.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(relativePath, out var expectedPath, out var page)
                        && MatchesOutputSpelling(relativePath, expectedPath))
                    {
                        if (entry is not FileInfo file) { continue; }
                        var stamp = new OutputStamp(file.Length, file.LastWriteTimeUtc);
                        if (page is not null)
                        {
                            if (page.Stamp != stamp) { stampsChanged = true; page.Stamp = stamp; }
                        }
                        else
                        {
                            foreach (var image in images[relativePath])
                            {
                                if (image.Stamp != stamp) { stampsChanged = true; image.Stamp = stamp; }
                            }
                        }
                        continue;
                    }
                    if (derived.Paths.Contains(relativePath) && !IsLink(entry) && entry.LastWriteTimeUtc <= derived.Listed
                        && !entry.Attributes.HasFlag(FileAttributes.ReadOnly)) { continue; }

                    strays.Add((relativePath, entry));
                }
            });
            directories = [.. children];
        }

        foreach (var (relativePath, entry) in strays)
        {
            var segments = relativePath.Split('/');
            var git = Array.FindIndex(segments, segment => segment.Equals(".git", StringComparison.OrdinalIgnoreCase));
            if (git >= 0)
            {
                throw OutputPathValidator.CreateContainsGitException(Root, string.Join('/', segments[..(git + 1)]));
            }
            if (IsLink(entry) && expected.Keys.Any(path => path.StartsWith(relativePath + "/", StringComparison.OrdinalIgnoreCase)))
            {
                throw LinkWhereSiteWrites(relativePath);
            }
        }
        Parallel.ForEach(strays, stray => AtomicFile.Delete(stray.Entry));

        if (!strays.IsEmpty)
        {
            PruneEmptyDirectories(new DirectoryInfo(Root), preserveMarker: true);
            _logger.OutputsRemoved(strays.Count);
        }
        return stampsChanged;
    }

    private InvalidOperationException LinkWhereSiteWrites(string relativePath)
    {
        return new InvalidOperationException($"Output directory '{Root}' contains a link at '{relativePath}', where the site writes files. Remove the link and publish again.");
    }

    private bool MatchesOutputSpelling(string actualPath, string expectedPath)
    {
        if (actualPath == expectedPath) { return true; }
        var directory = new DirectoryInfo(Root);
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

    private (HashSet<string> Paths, DateTime Listed, bool NowProduced) ReadDerivedOutputs(Dictionary<string, BuildManifestPage?> expected)
    {
        var derived = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(_derivedOutputsPath)) { return (derived, default, false); }
        var listed = File.GetLastWriteTimeUtc(_derivedOutputsPath);
        var nowProduced = false;
        foreach (var line in File.ReadLines(_derivedOutputsPath))
        {
            if (!Path.IsPathFullyQualified(line)) { continue; }
            var path = PathContainment.Normalize(line);
            if (path.Length <= Root.Length || !PathContainment.Contains(Root, path)) { continue; }
            var relativePath = Relative(path);
            if (expected.ContainsKey(relativePath)) { nowProduced = true; }
            else { derived.Add(relativePath); }
        }
        return (derived, listed, nowProduced);
    }

    private static string HashIdentity(string identity)
    {
        for (var directory = new DirectoryInfo(identity); directory is not null; directory = directory.Parent)
        {
            if (directory.LinkTarget is not null && directory.ResolveLinkTarget(returnFinalTarget: true) is { } target)
            {
                identity += $"\0{directory.FullName}\0{target.FullName}";
            }
        }
        return BuildFingerprint.HashText(identity);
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
            if (IsLink(directory) || (preserveMarker && directory.Name.Equals(Marker, StringComparison.OrdinalIgnoreCase))) { continue; }
            PruneEmptyDirectories(directory);
            if (!directory.EnumerateFileSystemInfos().Any())
            {
                directory.Delete();
            }
        }
    }

    private static bool IsLink(FileSystemInfo entry) =>
        entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null;
}

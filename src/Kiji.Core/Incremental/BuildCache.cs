using System.Buffers;
using System.Text.Json;

namespace Kiji.Incremental;

internal sealed class BuildCache(string directory, string workDirectory)
{
    private readonly string _manifestPath = Path.Combine(directory, "manifest.json");

    internal ArtifactCache Artifacts { get; } = new(directory);

    internal string WorkDirectory { get; } = workDirectory;

    internal BuildManifest? LoadManifest(CancellationToken cancellationToken)
    {
        if (!File.Exists(_manifestPath))
        {
            return null;
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var manifest = BuildManifestSerializer.Deserialize(File.ReadAllBytes(_manifestPath));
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

    internal void LoadHtml(BuildManifest manifest)
    {
        try
        {
            var bytes = File.ReadAllBytes(Path.Combine(directory, manifest.HtmlFile));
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

    internal void SaveManifest(BuildManifest manifest, BuildManifest? previous, bool stampsChanged, string outputDirectory,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);

        cancellationToken.ThrowIfCancellationRequested();
        if (!manifest.IsValid(requireHtmlFile: false)) { throw new InvalidDataException("Invalid or conflicting build outputs."); }
        foreach (var page in manifest.Pages)
        {
            foreach (var output in page.AdditionalOutputs)
            {
                Artifacts.EnsureStored(output.Hash, Path.Combine(outputDirectory, output.RelativePath));
            }
        }
        if (previous is null || manifest.OptionsHash != previous.OptionsHash
            || !manifest.CodeDependencies.SequenceEqual(previous.CodeDependencies)
            || !manifest.Pages.SequenceEqual(previous.Pages)
            || !manifest.StaticFiles.SequenceEqual(previous.StaticFiles)
            || !manifest.Artifacts.SequenceEqual(previous.Artifacts))
        {
            var htmlFile = "html-" + Guid.NewGuid().ToString("N") + ".bin";
            var htmlPath = Path.Combine(directory, htmlFile);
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
            if (stampsChanged || manifest.OutputDirectoryHash != previous.OutputDirectoryHash)
            {
                WriteManifest(manifest);
            }
        }
        Collect(manifest);
    }

    private void WriteManifest(BuildManifest manifest)
    {
        var json = new ArrayBufferWriter<byte>(Math.Max(64 * 1024, manifest.Pages.Count * 1024));
        BuildManifestSerializer.Serialize(json, manifest);
        ArtifactCache.WriteAtomic(_manifestPath, json.WrittenSpan);
    }

    private void Collect(BuildManifest manifest)
    {
        File.Delete(Path.Combine(directory, "build-manifest.json"));
        foreach (var path in Directory.EnumerateFiles(directory, "html-*.bin"))
        {
            if (Path.GetFileName(path) != manifest.HtmlFile) { File.Delete(path); }
        }
        if (Directory.Exists(WorkDirectory)) { Directory.Delete(WorkDirectory, recursive: true); }
        var records = Path.Combine(directory, "image-records");
        var live = manifest.Pages.SelectMany(p => p.Images).ToHashSet(StringComparer.Ordinal);
        if (Directory.Exists(records))
        {
            foreach (var path in Directory.EnumerateFiles(records))
            {
                if (!live.Contains(Path.GetFileNameWithoutExtension(path))) { File.Delete(path); }
            }
        }
        var retiredPages = Path.Combine(directory, "pages");
        if (Directory.Exists(retiredPages)) { Directory.Delete(retiredPages, recursive: true); }
        Artifacts.Collect(manifest.Pages.SelectMany(p => p.AdditionalOutputs.Select(o => o.Hash)));
    }
}

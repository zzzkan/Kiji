using System.Text.Json;
using Kiji.Incremental;
using Kiji.Rendering;

namespace Kiji.Images;

internal static class ImageArtifactProcessor
{
    internal static async Task<ProcessedImageInfo> ProcessAsync(IImageProcessor processor,
        string source, string output, string? cacheDirectory, string workDirectory, CancellationToken cancellationToken)
    {
        var sourceBytes = await File.ReadAllBytesAsync(source, cancellationToken);
        var sourceHash = BuildFingerprint.HashBytes(sourceBytes);
        var sourceName = processor is IContentAddressedImageProcessor ? NormalizeCasing(Path.GetFileName(source)) : Path.GetFileName(source);
        var dependencies = PageRenderContext.Current?.Dependencies;
        dependencies?.AddFile(source, sourceHash);
        var identity = cacheDirectory is null && dependencies is null ? null : ImageProcessorIdentity.Get(processor);
        dependencies?.AddValue(DependencyCatalog.ImageProcessorKey, identity);
        dependencies?.AddImageRequest(source, output);
        if (cacheDirectory is null || identity is null)
        {
            dependencies?.DisableCache();
            if (processor is IContentAddressedImageProcessor builtIn)
            {
                return await builtIn.ProcessBytesAsync(sourceBytes, sourceName, sourceHash, output, cancellationToken);
            }
            return (await GenerateAsync(processor, sourceBytes, sourceHash, output, null, sourceName, workDirectory, cancellationToken)).Info;
        }
        var root = Path.GetDirectoryName(cacheDirectory)!;
        var cache = new ArtifactCache(root);
        var key = BuildFingerprint.HashText("shared-images-v1:" + identity + ":" + sourceName + ":" + sourceHash);
        dependencies?.AddImage(key);
        var recordPath = Path.Combine(root, "image-records", key + ".json");
        using var generation = await ImageGenerationLock.AcquireAsync(recordPath, cancellationToken);
        if (await RestoreAsync(cache, recordPath, output, cancellationToken) is { } restored) { return restored; }

        var result = await GenerateAsync(processor, sourceBytes, sourceHash, output, cache, sourceName, workDirectory, cancellationToken);
        var payload = JsonSerializer.Serialize(result, ImageCacheJsonContext.Default.CachedImageResult);
        ArtifactCache.WriteAtomic(recordPath, JsonSerializer.SerializeToUtf8Bytes(
            new ImageCacheEnvelope(BuildFingerprint.HashText(payload), payload), ImageCacheJsonContext.Default.ImageCacheEnvelope));
        return result.Info;
    }

    private static async Task<ProcessedImageInfo?> RestoreAsync(ArtifactCache cache, string recordPath, string output, CancellationToken cancellationToken)
    {
        if (!File.Exists(recordPath)) { return null; }
        try
        {
            var envelope = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(recordPath, cancellationToken), ImageCacheJsonContext.Default.ImageCacheEnvelope);
            if (envelope?.Payload is not { } payload || BuildFingerprint.HashText(payload) != envelope.Digest) { return null; }
            var record = JsonSerializer.Deserialize(payload, ImageCacheJsonContext.Default.CachedImageResult);
            if (record is { Info: { OriginalWidth: > 0, OriginalHeight: > 0, Variants: { } variants }, Hashes: { } hashes }
                && variants.Count == hashes.Count
                && variants.All(static variant => variant is { Width: > 0 } && BuildManifest.IsRelativeOutput(variant.FileName))
                && variants.Zip(hashes).All(entry => cache.Restore(entry.Second, Path.Combine(output, entry.First.FileName))))
            {
                return record.Info;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        return null;
    }

    internal static void ClearWork(string workDirectory)
    {
        try { Directory.Delete(workDirectory, recursive: true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    private static async Task<CachedImageResult> GenerateAsync(IImageProcessor processor,
        byte[] sourceBytes, string sourceHash, string output, ArtifactCache? cache, string sourceName, string workDirectory, CancellationToken cancellationToken)
    {
        var work = Path.Combine(workDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        try
        {
            var generated = Path.Combine(work, "output");
            Directory.CreateDirectory(generated);
            ProcessedImageInfo info;
            if (processor is IContentAddressedImageProcessor builtIn)
            {
                info = await builtIn.ProcessBytesAsync(sourceBytes, sourceName, sourceHash, generated, cancellationToken);
            }
            else
            {
                var sourceCopy = Path.Combine(work, "source", sourceName);
                Directory.CreateDirectory(Path.GetDirectoryName(sourceCopy)!);
                await File.WriteAllBytesAsync(sourceCopy, sourceBytes, cancellationToken);
                info = await processor.ProcessAsync(sourceCopy, generated, cancellationToken);
                var frozen = new Dictionary<string, string>(StringComparer.Ordinal);
                info = info with
                {
                    Variants = [.. info.Variants.Select(variant =>
                {
                    if (!frozen.TryGetValue(variant.FileName, out var name))
                    {
                        name = FreezeVariant(generated, variant.FileName);
                        frozen.Add(variant.FileName, name);
                    }
                    return variant with { FileName = name };
                })]
                };
            }
            cancellationToken.ThrowIfCancellationRequested();
            var hashes = info.Variants.Select(variant =>
            {
                if (!BuildManifest.IsRelativeOutput(variant.FileName)) { throw new InvalidDataException("Invalid image variant path."); }
                var path = Path.Combine(generated, variant.FileName);
                return cache?.Store(path) ?? BuildFingerprint.HashFile(path);
            }).ToArray();
            foreach (var (variant, hash) in info.Variants.Zip(hashes))
            {
                var destination = Path.Combine(output, variant.FileName);
                if (cache is null)
                {
                    var existing = BuildFingerprint.HashFile(destination);
                    if (existing == hash) { continue; }
                    try
                    {
                        ArtifactCache.WriteAtomic(destination, await File.ReadAllBytesAsync(
                            Path.Combine(generated, variant.FileName), cancellationToken), overwrite: existing != BuildFingerprint.Missing);
                    }
                    catch (IOException) when (BuildFingerprint.HashFile(destination) == hash)
                    {
                    }
                }
                else if (!cache.Restore(hash, destination))
                {
                    throw new IOException("Cannot materialize a generated image.");
                }
                if (processor is not IContentAddressedImageProcessor) { PageRenderContext.Current?.SharedRenders?.AddOutput(destination); }
            }
            cancellationToken.ThrowIfCancellationRequested();
            return new CachedImageResult(info, hashes);
        }
        finally
        {
            ClearWork(work);
        }
    }

    private static string NormalizeCasing(string path) => NormalizeFileName(path).ToUpperInvariant().ToLowerInvariant().Replace(":", "%3A", StringComparison.Ordinal);

    private static string NormalizeFileName(string name)
    {
        if (name.AsSpan().IndexOfAnyInRange('\uD800', '\uDFFF') < 0) { return name.Normalize(); }
        var result = new System.Text.StringBuilder();
        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];
            if (char.IsHighSurrogate(character) && index + 1 < name.Length && char.IsLowSurrogate(name[index + 1]))
            { result.Append(character).Append(name[++index]); }
            else if (char.IsSurrogate(character)) { result.Append('%').Append(((int)character).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)); }
            else { result.Append(character); }
        }
        return result.ToString().Normalize();
    }

    private static string FreezeVariant(string directory, string fileName)
    {
        if (!BuildManifest.IsRelativeOutput(fileName)) { throw new InvalidDataException("Invalid image variant path."); }
        var source = Path.Combine(directory, fileName);
        var hash = BuildFingerprint.HashFile(source);
        if (!ArtifactCache.IsHash(hash)) { throw new IOException($"Cannot read generated image variant '{fileName}'."); }
        var name = hash[..16] + "/" + NormalizeCasing(fileName.Replace('\\', '/'));
        var destination = Path.Combine(directory, name);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        File.Move(source, destination, overwrite: true);
        return name;
    }
}

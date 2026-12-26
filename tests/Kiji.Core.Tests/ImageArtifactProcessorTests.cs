using Kiji.Images;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class ImageArtifactProcessorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"kiji-image-artifact-{Guid.NewGuid():N}");

    [Fact]
    public async Task UncachedVariant_WithANameNearTheFileSystemLimit_IsPublished()
    {
        Directory.CreateDirectory(_root);
        var source = Path.Combine(_root, "photo.png");
        await File.WriteAllBytesAsync(source, [1]);
        var output = Path.Combine(_root, "dev-site");
        var name = new string('v', 240) + ".svg";

        var info = await ImageArtifactProcessor.ProcessAsync(new NamedVariantProcessor(name), source, output,
            cacheDirectory: null, Path.Combine(_root, "work"), default);

        var published = Path.Combine(output, Assert.Single(info.Variants).FileName);
        Assert.Equal(name, Path.GetFileName(published));
        Assert.Equal("<svg/>", await File.ReadAllTextAsync(published));
        Assert.Single(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) { Directory.Delete(_root, recursive: true); }
    }

    private sealed class NamedVariantProcessor(string name) : IImageProcessor
    {
        public string CacheIdentity => "named-variant";

        public async Task<ProcessedImageInfo> ProcessAsync(string sourceFilePath, string outputDirectory,
            CancellationToken cancellationToken = default)
        {
            await File.WriteAllTextAsync(Path.Combine(outputDirectory, name), "<svg/>", cancellationToken);
            return new ProcessedImageInfo { OriginalWidth = 2, OriginalHeight = 2, Variants = [new(name, 2)] };
        }
    }
}

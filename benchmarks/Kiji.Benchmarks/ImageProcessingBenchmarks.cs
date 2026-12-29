using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Engines;
using Kiji.Images;
using Kiji.Images.Skia;
using SkiaSharp;

namespace Kiji.Benchmarks;

[MemoryDiagnoser]
[SimpleJob(RunStrategy.Monitoring, launchCount: 1, warmupCount: 1, iterationCount: 5, invocationCount: 1)]
public class ImageProcessingBenchmarks
{
    private readonly ImageProcessor _processor = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"kiji-image-bench-{Guid.NewGuid():N}");
    private readonly string[] _sources = new string[4];
    private string Cache => Path.Combine(_root, "cache");
    private string Output => Path.Combine(_root, "output");

    [Params(640, 2400)] public int Width { get; set; }
    [Params(false, true)] public bool Shared { get; set; }
    [Params(false, true)] public bool Cold { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        Directory.CreateDirectory(_root);
        for (var i = 0; i < _sources.Length; i++)
        {
            _sources[i] = Path.Combine(_root, $"source-{(Shared ? 0 : i)}.png");
            if (File.Exists(_sources[i])) { continue; }
            using var image = new SKBitmap(Width, Width * 3 / 4, SKColorType.Rgba8888, SKAlphaType.Unpremul);
            for (var y = 0; y < image.Height; y++)
            {
                for (var x = 0; x < image.Width; x++)
                {
                    image.SetPixel(x, y, new SKColor((byte)(x * 255 / Width), (byte)(y * 255 / image.Height), (byte)((x + y + i) % 256)));
                }
            }
            using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
            await File.WriteAllBytesAsync(_sources[i], encoded.ToArray());
        }

        await ProcessImages();
    }

    [IterationSetup]
    public void Reset()
    {
        if (Cold && Directory.Exists(Cache)) { Directory.Delete(Cache, true); }
        if (Directory.Exists(Output)) { Directory.Delete(Output, true); }
    }

    [Benchmark]
    public Task ProcessImages() => Task.WhenAll(_sources.Select(source =>
        ImageArtifactProcessor.ProcessAsync(_processor, source,
            Output,
            Path.Combine(Cache, "images"), Path.Combine(_root, "work"), default)));

    [GlobalCleanup]
    public void Cleanup()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        Console.WriteLine($"// peak-working-set-bytes: {process.PeakWorkingSet64}");
        Directory.Delete(_root, true);
    }
}

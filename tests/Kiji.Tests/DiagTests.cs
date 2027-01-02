using System.Diagnostics;
using Kiji.Tests.TestSite;
using Xunit;

namespace Kiji.Tests;

public sealed class DiagTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kiji-diag-").FullName;

    [Theory]
    [InlineData(6, 1000, false)]
    [InlineData(6, 300, true)]
    [InlineData(4_000_000, 60, false)]
    [InlineData(4_000_000, 60, true)]
    public async Task HandleRelease(int size, int count, bool abort)
    {
        var assets = Directory.CreateDirectory(Path.Combine(_root, "wwwroot")).FullName;
        var builder = TestSiteFactory.CreateSite(_root, assets, outputPath: null);
        await using var app = builder.BuildSite();
        await using var served = await app.ServeAsync(reporter: new DevServerStatusReporter(TextWriter.Null, useEmoji: false));
        int first = 0, stuck = 0;
        var worst = TimeSpan.Zero;
        for (var i = 0; i < count; i++)
        {
            var file = Path.Combine(assets, $"added{i}.svg");
            await File.WriteAllBytesAsync(file, new byte[size]);
            if (abort)
            {
                using var response = await served.Client.GetAsync($"/added{i}.svg", HttpCompletionOption.ResponseHeadersRead);
            }
            else
            {
                Assert.Equal(size, (await served.Client.GetByteArrayAsync($"/added{i}.svg")).Length);
            }
            var watch = Stopwatch.StartNew();
            var attempts = 0;
            while (true)
            {
                try { File.Delete(file); break; }
                catch (IOException) when (watch.Elapsed < TimeSpan.FromSeconds(5)) { attempts++; Thread.Yield(); }
                catch (IOException) { stuck++; break; }
            }
            if (attempts > 0) { first++; if (watch.Elapsed > worst) { worst = watch.Elapsed; } }
        }
        Console.WriteLine($"DIAG size={size} abort={abort} files={count} firstDeleteFailed={first} worstMs={worst.TotalMilliseconds:F2} heldOver5s={stuck}");
        Assert.Equal(0, stuck);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}

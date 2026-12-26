using System.Text.Json;
using Kiji.Incremental;

namespace Kiji.Testing;

internal static class TestManifest
{
    internal static async Task<BuildManifest> ReadAsync(string siteRoot)
    {
        var cache = Path.Combine(siteRoot, ".kiji", "cache");
        var manifest = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(Path.Combine(cache, "manifest.json")),
            BuildManifestJsonContext.Default.BuildManifest)!;
        var html = await File.ReadAllBytesAsync(Path.Combine(cache, manifest.HtmlFile));
        foreach (var page in manifest.Pages) { page.Html = html.AsMemory(page.HtmlOffset, page.HtmlLength); }
        return manifest;
    }
}

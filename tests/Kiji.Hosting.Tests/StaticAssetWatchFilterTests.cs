using System.Text.Json.Nodes;
using Kiji.StaticAssets;
using Kiji.Testing;
using Xunit;

namespace Kiji.Hosting.Tests;

public sealed class StaticAssetWatchFilterTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kiji-asset-watch-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void DiscoveryPatterns_TrackNewFilesAndDirectoryMovesWithoutWatchingOtherSources()
    {
        var manifestPath = Path.Combine(_root, "assets.json");
        TestSiteAssets.WriteManifest(manifestPath, [], [_root], discover: true);
        var json = JsonNode.Parse(File.ReadAllText(manifestPath))!;
        var pattern = json["Root"]!["Patterns"]!.DeepClone();
        pattern[0]!["Pattern"] = "**/*.css";
        pattern[0]!["Depth"] = 2;
        json["Root"] = new JsonObject
        {
            ["Children"] = new JsonObject
            {
                ["_content"] = new JsonObject
                {
                    ["Children"] = new JsonObject { ["Library"] = new JsonObject { ["Patterns"] = pattern } },
                },
            },
        };
        File.WriteAllText(manifestPath, json.ToJsonString());
        var initialDirectory = Path.Combine(_root, "initial");
        Directory.CreateDirectory(initialDirectory);
        File.WriteAllText(Path.Combine(initialDirectory, "site.css"), "initial");
        var filter = new StaticAssetWatchFilter(_root, StaticAssetManifest.Load(manifestPath, null, new Uri("https://example.com/")));
        Directory.Delete(initialDirectory, recursive: true);
        Assert.True(filter.AffectsAsset(initialDirectory));
        Assert.False(filter.AffectsAsset(Path.Combine(_root, "Card.razor")));
        Assert.False(filter.AffectsAsset(Path.Combine(_root, "ignored.js")));
        Assert.False(filter.AffectsAsset(_root + "-other/site.css"));

        var added = Path.Combine(_root, "new", "site.css");
        Assert.True(filter.AffectsAsset(added));
        Assert.True(filter.AffectsAsset(Path.GetDirectoryName(added)!));
        var movedDirectory = Path.Combine(_root, "moved");
        Directory.CreateDirectory(movedDirectory);
        File.WriteAllText(Path.Combine(movedDirectory, "new.css"), "moved asset");
        Assert.True(filter.AffectsAsset(movedDirectory));
        Directory.Delete(movedDirectory, recursive: true);
        Assert.True(filter.AffectsAsset(movedDirectory));
    }
}

using System.Text;
using Kiji.Incremental;
using Microsoft.AspNetCore.Components;

namespace Kiji.Rendering;

internal sealed class AssetResources
{
    internal static AssetResources Empty { get; } = new(ResourceAssetCollection.Empty, static url => url);
    private readonly Lazy<ImportMapDefinition> _importMap;
    private readonly Func<string, string> _resolveUrl;

    internal AssetResources(ResourceAssetCollection collection, Func<string, string> resolveUrl)
    {
        Collection = collection;
        _resolveUrl = resolveUrl;
        var identity = new StringBuilder();
        foreach (var resource in collection.OrderBy(static asset => asset.Url, StringComparer.Ordinal))
        {
            BuildFingerprint.AppendPart(identity, resource.Url);
            foreach (var property in resource.Properties ?? [])
            {
                BuildFingerprint.AppendPart(identity, property.Name);
                BuildFingerprint.AppendPart(identity, property.Value);
            }
        }
        Fingerprint = BuildFingerprint.HashText(identity.ToString());
        _importMap = new(() => CreateImportMap(collection, resolveUrl));
    }

    private static ImportMapDefinition CreateImportMap(ResourceAssetCollection collection, Func<string, string> resolveUrl)
    {
        Dictionary<string, string>? imports = null;
        Dictionary<string, string>? integrity = null;
        foreach (var asset in collection)
        {
            if (asset.Properties is null
                || !(asset.Url.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase) || asset.Url.EndsWith(".js", StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }
            foreach (var property in asset.Properties)
            {
                if (string.Equals(property.Name, "integrity", StringComparison.OrdinalIgnoreCase))
                {
                    (integrity ??= new(StringComparer.Ordinal))[asset.Url] = property.Value;
                }
                else if (string.Equals(property.Name, "label", StringComparison.OrdinalIgnoreCase))
                {
                    (imports ??= new(StringComparer.Ordinal))[resolveUrl(property.Value)] = asset.Url;
                }
            }
        }
        return new ImportMapDefinition(imports, null, integrity);
    }

    internal AssetResources WithFiles(IEnumerable<string> paths) => new(
        new ResourceAssetCollection([.. Collection, .. paths.Select(path =>
            new ResourceAsset(_resolveUrl(path), [new ResourceAssetProperty("label", path)]))]),
        _resolveUrl);

    internal ResourceAssetCollection Collection { get; }
    internal string Fingerprint { get; }

    internal ResourceAssetCollection Read()
    {
        PageRenderContext.Current?.Dependencies?.UseAssets(Fingerprint);
        return Collection;
    }

    internal ImportMapDefinition ReadImportMap()
    {
        Read();
        return _importMap.Value;
    }
}

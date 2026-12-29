namespace Kiji.Incremental;

internal sealed record BuildManifestDependency(
    string Kind,
    string Key,
    string Fingerprint)
{
    internal const string FileKind = "file";
    internal const string ValueKind = "value";
    internal const string AssetsKind = "assets";
}

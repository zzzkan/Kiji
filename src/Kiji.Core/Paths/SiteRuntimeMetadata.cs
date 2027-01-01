namespace Kiji.Paths;

internal sealed record SiteRuntimeMetadata(
    string? FailurePath = null, string? CaughtExceptionsPath = null, string? CompletionPath = null,
    string? ProjectDirectory = null, string? OutputPath = null, string? JitProfileDirectory = null, string? DerivedOutputsPath = null,
    string? ServiceWorkerAssetsManifest = null, string? ServiceWorkerPath = null, string? RuntimeConfigPath = null)
{
    internal static readonly string[] CheckoutSpecificSettings =
        ["Kiji.ProjectDirectory", "Kiji.OutputPath", "Kiji.JitProfileDirectory", "Kiji.DerivedOutputsPath", "Kiji.RuntimeConfigPath",
            "Kiji.FailurePath", "Kiji.CaughtExceptionsPath", "Kiji.CompletionPath", "Kiji.WatchProviderKey"];

    internal static SiteRuntimeMetadata Read(Func<string, object?> read)
    {
        return new(
            read("Kiji.FailurePath") as string,
            read("Kiji.CaughtExceptionsPath") as string,
            read("Kiji.CompletionPath") as string,
            read("Kiji.ProjectDirectory") as string,
            read("Kiji.OutputPath") as string,
            read("Kiji.JitProfileDirectory") as string,
            read("Kiji.DerivedOutputsPath") as string,
            read("Kiji.ServiceWorkerAssetsManifest") as string,
            read("Kiji.ServiceWorkerPath") as string,
            read("Kiji.RuntimeConfigPath") as string);
    }
}

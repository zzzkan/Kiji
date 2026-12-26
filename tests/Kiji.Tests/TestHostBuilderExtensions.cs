using Kiji.Definition;
using Kiji.Incremental;
using Kiji.Paths;

namespace Kiji.Tests;

internal static class TestHostBuilderExtensions
{
    internal static TestSiteHost BuildSite(this HostApplicationBuilder builder) => new(builder.Build());
    internal static HostApplicationBuilder RegisterContent<T>(this HostApplicationBuilder builder,
        Func<IServiceProvider, IReadOnlyList<(string Id, T Item, string? Digest)>> loader)
        where T : class => builder.RegisterContent<T>((services, _) => [.. loader(services)
            .Select(static entry => new ContentEntry<T>(entry.Id, entry.Item, entry.Digest, entry.Digest, null))]);
    internal static SiteExecutionPaths GetSitePaths(this HostApplicationBuilder builder) =>
        (SiteExecutionPaths)builder.Services.Single(descriptor => descriptor.ServiceType == typeof(SiteExecutionPaths)).ImplementationInstance!;
    internal static SiteInfo GetSiteInfo(this HostApplicationBuilder builder) =>
        ((StaticSiteOptions)builder.Services.Single(descriptor => descriptor.ServiceType == typeof(StaticSiteOptions)).ImplementationInstance!).SiteInfo!;
}

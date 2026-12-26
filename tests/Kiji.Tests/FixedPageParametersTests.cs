using Kiji.Paths;
using Kiji.Tests.TestSite.TypedParameters;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Kiji.Tests;

public sealed class FixedPageParametersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("kiji-fixed-parameters-").FullName;

    [Fact]
    public async Task FixedPage_UsesDefaultsUntilParametersAreSupplied()
    {
        var log = new ContentRenderLog();
        var output = Path.Combine(_root, "dist", "fixed-parameters", "index.html");
        async Task PublishAsync(IEnumerable<object>? parameters = null)
        {
            var builder = TestSiteFactory.CreateBuilder(new SiteExecutionPaths(_root), typeof(FixedParameterPage));
            builder.UseSiteInfo(TestArticleContents.CreateSiteInfo());
            builder.Services.AddSingleton(log);
            if (parameters is not null) { builder.AddPageParameters<FixedParameterPage>(_ => parameters); }
            await using var site = builder.BuildSite();
            await site.PublishAsync("dist");
        }

        await PublishAsync();
        await PublishAsync();
        Assert.Equal(1, log.Counts["Default title"]);
        Assert.Contains("Default title|7|", await File.ReadAllTextAsync(output), StringComparison.Ordinal);

        await PublishAsync([new { Title = "Supplied" }]);
        Assert.Equal(1, log.Counts["Supplied"]);
        Assert.Contains("Supplied|7|", await File.ReadAllTextAsync(output), StringComparison.Ordinal);

        await PublishAsync([]);
        Assert.False(File.Exists(output));
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);
}

using Kiji.Routing;
using Microsoft.AspNetCore.Components;
using Xunit;

namespace Kiji.Hosting.Tests;

public sealed class HotReloadHandlerTests
{
    [Fact]
    public void ClearCache_DropsAssemblyRouteAndParameterMetadata()
    {
        var scanned = PageDiscovery.FromAssembly(typeof(ItemPage).Assembly);
        var typed = PageDiscovery.FromType(typeof(ItemPage));
        var parameters = PageDiscovery.Parameters(typeof(ItemPage));

        HotReloadHandler.ClearCache([typeof(ItemPage)]);

        Assert.NotSame(scanned, PageDiscovery.FromAssembly(typeof(ItemPage).Assembly));
        var refreshed = PageDiscovery.FromType(typeof(ItemPage));
        Assert.NotSame(typed, refreshed);
        Assert.Equal(["/fixed/", "/items/{Value}/"], refreshed.Select(static page => page.SourceIdentifier).Order(StringComparer.Ordinal));
        var refreshedParameters = PageDiscovery.Parameters(typeof(ItemPage));
        Assert.NotSame(parameters, refreshedParameters);
        Assert.Equal(typeof(string), refreshedParameters["Value"].PropertyType);
    }

    [Route("/fixed/"), Route("/items/{Value}/")]
    public sealed class ItemPage : ComponentBase
    {
        [Parameter] public string Value { get; set; } = string.Empty;
    }
}

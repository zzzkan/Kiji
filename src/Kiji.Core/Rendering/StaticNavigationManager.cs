using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Kiji.Rendering;

internal sealed class StaticNavigationManager : NavigationManager
{
    public StaticNavigationManager(IServiceProvider services)
    {
        if (PageRenderContext.Current is null) { return; }

        var site = services.GetRequiredService<SiteInfo>();
        var page = services.GetRequiredService<PageInfo>();
        Initialize(site.BaseUrl.AbsoluteUri, page.Url.AbsoluteUri);
        OnNotFound += (_, _) => throw new NotSupportedException(
            $"NavigationManager.NotFound is not supported during static rendering, but page '{Uri}' called it. "
            + "Generate pages only for content that exists, and set the 404 page with UseNotFoundPage.");
    }

    protected override void EnsureInitialized()
    {
        throw new InvalidOperationException("NavigationManager is only available during page rendering.");
    }

    protected override void NavigateToCore(string uri, NavigationOptions options)
    {
        throw new NotSupportedException(
            "NavigationManager.NavigateTo and Refresh are not supported during static rendering. "
            + "Render links or configure redirects in your hosting platform.");
    }
}

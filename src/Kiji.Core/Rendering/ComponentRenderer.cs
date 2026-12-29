using System.Text.Encodings.Web;
using System.Text.Unicode;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

namespace Kiji.Rendering;

internal sealed class ComponentRenderer(IServiceProvider services)
{
    internal static void AddComponentRenderingServices(IServiceCollection services)
    {
        services.AddScoped<IErrorBoundaryLogger, StaticErrorBoundaryLogger>();
        services.AddSingleton(_ => HtmlEncoder.Create(UnicodeRanges.All));
        services.AddScoped(static provider =>
        {
            var context = PageRenderContext.Current ?? throw new InvalidOperationException(
                "PageInfo is only available during page rendering.");
            var site = provider.GetRequiredService<SiteInfo>();
            return new PageInfo(site.ResolveUrl(context.RoutePath));
        });
        services.AddScoped<NavigationManager, StaticNavigationManager>();
        services.AddScoped<IComponentActivator, StaticComponentActivator>();
        services.AddScoped<IJSRuntime, UnsupportedJavaScriptRuntime>();
    }

    internal async Task RenderComponentToAsync<TComponent>(TextWriter output, Dictionary<string, object?> parameters)
        where TComponent : IComponent
    {
        await using var scope = services.CreateAsyncScope();
        await using var renderer = new AssetHtmlRenderer(
            scope.ServiceProvider, scope.ServiceProvider.GetRequiredService<ILoggerFactory>(),
            PageRenderContext.Current?.Assets ?? AssetResources.Empty);
        await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var document = renderer.BeginRenderingComponent(typeof(TComponent), ParameterView.FromDictionary(parameters));
            await document.QuiescenceTask;
            document.WriteHtmlTo(output);
        });
    }
}

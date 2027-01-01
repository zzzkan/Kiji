using Kiji.Rendering;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;

namespace Kiji.Testing;

internal static class ComponentRendering
{
    internal static ServiceProvider CreateServices(Action<IServiceCollection>? configure = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new SiteInfo { Name = "Components", BaseUrl = new Uri("https://example.test/") });
        ComponentRenderer.AddComponentRenderingServices(services);
        configure?.Invoke(services);
        return services.BuildServiceProvider(validateScopes: true);
    }

    internal static async Task<string> RenderComponentAsync<TComponent>(
        this ComponentRenderer renderer,
        Dictionary<string, object?>? parameters = null)
        where TComponent : IComponent
    {
        using var output = new StringWriter();
        await renderer.RenderComponentToAsync<TComponent>(output, parameters ?? []);
        return output.ToString();
    }
}

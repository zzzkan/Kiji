using Kiji.Rendering;
using Microsoft.AspNetCore.Components;

namespace Kiji.Tests;

internal static class TestComponentRendererExtensions
{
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

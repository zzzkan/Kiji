using Kiji.Rendering;
using Kiji.Testing;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class ComponentRendererTests
{
    [Fact]
    public async Task RenderComponentAsync_ErrorBoundaryRendersAsyncFallbackWithoutLoggingProviders()
    {
        await using var services = ComponentRendering.CreateServices();

        Assert.Equal("Boundary fallback", await new ComponentRenderer(services).RenderComponentAsync<ErrorBoundaryComponent>());
    }

    private sealed class ErrorBoundaryComponent : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<ErrorBoundary>(0);
            builder.AddComponentParameter(1, nameof(ErrorBoundary.ChildContent), (RenderFragment)(content =>
            {
                content.OpenComponent<FailingComponent>(0);
                content.CloseComponent();
            }));
            builder.AddComponentParameter(2, nameof(ErrorBoundary.ErrorContent),
                (RenderFragment<Exception>)(_ => content => content.AddContent(0, "Boundary fallback")));
            builder.CloseComponent();
        }
    }

    private sealed class FailingComponent : ComponentBase
    {
        protected override async Task OnInitializedAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("Private failure");
        }
    }
}

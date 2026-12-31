using Kiji.Paths;
using Kiji.Rendering;
using Kiji.Testing;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    [Theory]
    [InlineData(LogLevel.Warning, "Outside a page: System.InvalidOperationException: Private failure")]
    [InlineData(LogLevel.Error, "")]
    public async Task RenderComponentAsync_OutsideAPage_ReportsCaughtExceptionsUnlessTheirLogLevelIsOff(LogLevel level, string expected)
    {
        var directory = Directory.CreateTempSubdirectory("kiji-caught-");
        try
        {
            var report = Path.Combine(directory.FullName, "caught.txt");
            await using var services = ComponentRendering.CreateServices(services => services
                .AddLogging(logging => logging.AddConsole().AddFilter("Microsoft.AspNetCore.Components.Web.ErrorBoundary", level))
                .AddSingleton(new ResolvedSitePaths { OutputDirectory = "", ImageWorkDirectory = "", CaughtExceptionsPath = report }));

            await new ComponentRenderer(services).RenderComponentAsync<ErrorBoundaryComponent>();

            Assert.Equal(expected, File.Exists(report) ? File.ReadAllText(report).TrimEnd() : "");
        }
        finally { directory.Delete(recursive: true); }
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

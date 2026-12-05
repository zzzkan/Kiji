using System.Diagnostics.CodeAnalysis;
using System.Text;
using Kiji.Components;
using Kiji.Rendering;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;

namespace Kiji.Hosting;

internal static class RenderingWarmup
{
    private static int s_started;

    internal static void Start()
    {
        if (Environment.ProcessorCount < 2 || Interlocked.Exchange(ref s_started, 1) != 0)
        {
            return;
        }

        _ = Task.Run(RunAsync);
    }

    [SuppressMessage("Design", "CA1031", Justification = "A failed warm-up changes only timing; the site reports its own errors.")]
    private static async Task RunAsync()
    {
        try
        {
            await WarmAsync();
        }
        catch (Exception)
        {
        }
    }

    internal static async Task<string> WarmAsync()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new SiteInfo { BaseUrl = new Uri("https://localhost/"), Name = "Warm-up" });
        ComponentRenderer.AddComponentRenderingServices(services);
        await using var provider = services.BuildServiceProvider();
        using var writer = new PooledUtf8TextWriter();
        await new ComponentRenderer(provider).RenderComponentToAsync<KijiRoot>(writer, new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [nameof(KijiRoot.PageType)] = typeof(WarmupPage),
            [nameof(KijiRoot.PageParameters)] = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { [nameof(WarmupPage.Title)] = "Title" },
            [nameof(KijiRoot.DefaultLayout)] = typeof(WarmupLayout),
        });
        writer.GetContentHash();
        return Encoding.UTF8.GetString(writer.ToArray());
    }

    private sealed class WarmupLayout : LayoutComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "main");
            builder.AddAttribute(1, "class", "layout");
            builder.AddContent(2, Body);
            builder.CloseElement();
        }
    }

    private sealed class WarmupPage : ComponentBase
    {
        [Parameter]
        public string? Title { get; set; }

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<PageTitle>(0);
            builder.AddComponentParameter(1, nameof(PageTitle.ChildContent), (RenderFragment)(title => title.AddContent(0, Title)));
            builder.CloseComponent();
            builder.OpenComponent<HeadContent>(2);
            builder.AddComponentParameter(3, nameof(HeadContent.ChildContent), (RenderFragment)(head => head.AddMarkupContent(0, "<meta name=\"description\" content=\"Description\">")));
            builder.CloseComponent();
            builder.OpenElement(4, "a");
            builder.AddAttribute(5, "href", "/");
            builder.AddContent(6, Title);
            builder.CloseElement();
            builder.AddMarkupContent(7, "<p>Body</p>");
        }
    }
}

using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;

namespace Kiji.Components;

internal sealed class KijiRoot : ComponentBase
{
    private static readonly ConcurrentDictionary<Type, Type?> LayoutCache = new();

    [Inject]
    public SiteInfo Site { get; set; } = default!;

    [Parameter]
    public Type PageType { get; set; } = default!;

    [Parameter]
    public IReadOnlyDictionary<string, object?>? PageParameters { get; set; }

    [Parameter]
    public Type? DefaultLayout { get; set; }

    internal static void ClearCache()
    {
        LayoutCache.Clear();
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.AddMarkupContent(0, "<!doctype html>");
        builder.OpenElement(1, "html");
        builder.AddAttribute(2, "lang", Site.Language);

        builder.OpenElement(3, "head");
        builder.OpenComponent<HeadOutlet>(4);
        builder.CloseComponent();
        builder.CloseElement();

        builder.OpenElement(5, "body");
        builder.AddContent(6, CreatePageFragment());
        builder.CloseElement();
        builder.CloseElement();
    }

    private RenderFragment CreatePageFragment()
    {
        RenderFragment fragment = RenderPage;

        var layoutType = GetLayoutType(PageType) ?? DefaultLayout;
        var seen = new HashSet<Type>();
        while (layoutType is not null)
        {
            if (!seen.Add(layoutType))
            {
                throw new InvalidOperationException(
                    $"Layout '{layoutType.FullName}' creates a circular layout chain.");
            }

            fragment = WrapInLayout(layoutType, fragment);
            layoutType = GetLayoutType(layoutType);
        }

        return fragment;
    }

    private static Type? GetLayoutType(Type type)
    {
        return LayoutCache.GetOrAdd(type, static t => t.GetCustomAttribute<LayoutAttribute>()?.LayoutType);
    }

    private static RenderFragment WrapInLayout(Type layoutType, RenderFragment body)
    {
        return builder =>
        {
            builder.OpenComponent(0, layoutType);
            builder.AddComponentParameter(1, nameof(LayoutComponentBase.Body), body);
            builder.CloseComponent();
        };
    }

    private void RenderPage(RenderTreeBuilder builder)
    {
        builder.OpenComponent(0, PageType);
        if (PageParameters is not null)
        {
            foreach (var (name, value) in PageParameters)
            {
                builder.AddComponentParameter(1, name, value);
            }
        }

        builder.CloseComponent();
    }
}

using Kiji.Components;
using Kiji.Rendering;
using Kiji.Testing;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Xunit;

namespace Kiji.Core.Tests;

public sealed class KijiRootTests
{
    [Fact]
    public async Task LayoutAttributeOnPage_OverridesDefaultLayout()
    {
        var html = await RenderAsync(typeof(PageWithAltLayout), defaultLayout: typeof(OuterLayout));

        Assert.Contains("alt-layout", html, StringComparison.Ordinal);
        Assert.DoesNotContain("outer-layout", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NestedLayouts_RenderInsideParentLayout()
    {
        var html = await RenderAsync(typeof(PageWithNestedLayout));

        var outerIndex = html.IndexOf("outer-layout", StringComparison.Ordinal);
        var innerIndex = html.IndexOf("inner-layout", StringComparison.Ordinal);
        var bodyIndex = html.IndexOf("nested-page-body", StringComparison.Ordinal);
        Assert.True(outerIndex >= 0 && innerIndex > outerIndex && bodyIndex > innerIndex);
    }

    [Fact]
    public async Task CircularLayoutChain_ThrowsInsteadOfLooping()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => RenderAsync(typeof(PageWithCircularLayout)));
    }

    [Fact]
    public async Task PageWithoutLayoutOrHead_RendersOnlyItsBody()
    {
        Assert.Contains("<head></head><body><p class=\"plain-page\">plain</p></body>",
            await RenderAsync(typeof(PlainPage)), StringComparison.Ordinal);
    }

    private static async Task<string> RenderAsync(Type page, Type? defaultLayout = null)
    {
        await using var services = ComponentRendering.CreateServices();
        return await new ComponentRenderer(services).RenderComponentAsync<KijiRoot>(new()
        {
            [nameof(KijiRoot.PageType)] = page,
            [nameof(KijiRoot.DefaultLayout)] = defaultLayout,
        });
    }

    private sealed class AltLayout : LayoutComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "class", "alt-layout");
            builder.AddContent(2, Body);
            builder.CloseElement();
        }
    }

    [Layout(typeof(AltLayout))]
    private sealed class PageWithAltLayout : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddContent(0, "alt page body");
        }
    }

    private sealed class OuterLayout : LayoutComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "class", "outer-layout");
            builder.AddContent(2, Body);
            builder.CloseElement();
        }
    }

    [Layout(typeof(OuterLayout))]
    private sealed class InnerLayout : LayoutComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "div");
            builder.AddAttribute(1, "class", "inner-layout");
            builder.AddContent(2, Body);
            builder.CloseElement();
        }
    }

    [Layout(typeof(InnerLayout))]
    private sealed class PageWithNestedLayout : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "p");
            builder.AddAttribute(1, "class", "nested-page-body");
            builder.AddContent(2, "nested");
            builder.CloseElement();
        }
    }

    [Layout(typeof(SelfReferencingLayout))]
    private sealed class SelfReferencingLayout : LayoutComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.AddContent(0, Body);
        }
    }

    [Layout(typeof(SelfReferencingLayout))]
    private sealed class PageWithCircularLayout : ComponentBase
    {
    }

    private sealed class PlainPage : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenElement(0, "p");
            builder.AddAttribute(1, "class", "plain-page");
            builder.AddContent(2, "plain");
            builder.CloseElement();
        }
    }
}

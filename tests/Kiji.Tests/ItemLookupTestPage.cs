using Kiji.Markdown;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Kiji.Tests;

[Route("/lookup/{Slug}/")]
public sealed class ItemLookupTestPage : ComponentBase
{
    [Inject]
    public ContentCollection<MarkdownContent<FrontMatter>> Posts { get; set; } = default!;

    [Inject]
    public ContentRenderLog Log { get; set; } = default!;

    [Parameter]
    public string Slug { get; set; } = string.Empty;

    [Parameter]
    public string ContentKey { get; set; } = string.Empty;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        Log.Record("lookup-" + Slug);
        builder.OpenElement(0, "h1");
        builder.AddContent(1, Posts[ContentKey].FrontMatter.Title);
        builder.CloseElement();
    }
}

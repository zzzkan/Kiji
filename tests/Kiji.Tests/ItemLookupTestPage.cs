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

    [Parameter]
    public MarkdownContent<FrontMatter>? Post { get; set; }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        Log.Record("lookup-" + Slug);
        builder.OpenElement(0, "h1");
        var post = Post ?? Posts[ContentKey];
        builder.AddContent(1, post.FrontMatter.Title);
        builder.CloseElement();
        builder.AddContent(2, post.Id);
    }
}

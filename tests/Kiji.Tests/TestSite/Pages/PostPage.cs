using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Kiji.Tests.TestSite.Pages;

[Route("/blog/{Slug}/")]
public sealed class PostPage : ComponentBase
{
    [Inject]
    public ContentCollection<Post> Posts { get; set; } = default!;

    [Parameter]
    public string Slug { get; set; } = string.Empty;

    [Parameter]
    public string ContentKey { get; set; } = string.Empty;

    private Post _post = default!;

    protected override void OnParametersSet()
    {
        _post = Posts[ContentKey];
    }

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenComponent<PageHead>(0);
        builder.AddAttribute(1, nameof(PageHead.Title), _post.Title);
        builder.AddAttribute(2, nameof(PageHead.Description), _post.Description);
        builder.CloseComponent();

        builder.OpenElement(3, "article");
        builder.OpenElement(4, "h1");
        builder.AddContent(5, _post.Title);
        builder.CloseElement();

        if (_post.Tags.Length > 0)
        {
            builder.OpenElement(6, "ul");
            foreach (var tag in _post.Tags)
            {
                builder.OpenRegion(7);
                builder.OpenElement(7, "li");
                builder.AddContent(8, tag);
                builder.CloseElement();
                builder.CloseRegion();
            }

            builder.CloseElement();
        }

        builder.OpenElement(20, "div");
        builder.AddAttribute(21, "class", "blog-content");
        builder.OpenElement(22, "p");
        builder.AddContent(23, _post.Title);
        builder.CloseElement();
        builder.CloseElement();
        builder.CloseElement();
    }
}

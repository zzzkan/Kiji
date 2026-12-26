using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;

namespace Kiji.Tests.TestSite.Pages;

[Route("/tags/{TagSlug}/")]
public sealed class TagsPage : ComponentBase
{
    [Inject]
    public ContentCollection<Post> Posts { get; set; } = default!;

    [Parameter]
    public string TagSlug { get; set; } = string.Empty;

    private List<Post> _posts = [];
    private string _tagName = string.Empty;

    protected override void OnParametersSet()
    {
        _tagName = Posts.SelectMany(static post => post.Tags).First(HasSlug);
        _posts = [.. Posts.Where(post => post.Tags.Any(HasSlug)).OrderByDescending(static post => post.CreatedAt)];
    }

    private bool HasSlug(string tag) => Post.TagSlug(tag) == TagSlug;

    protected override void BuildRenderTree(RenderTreeBuilder builder)
    {
        builder.OpenComponent<PageHead>(0);
        builder.AddAttribute(1, nameof(PageHead.Title), $"Tag: {_tagName}");
        builder.AddAttribute(2, nameof(PageHead.Description), $"Tagとして'{_tagName}'が付けられた記事一覧です。");
        builder.CloseComponent();

        builder.OpenElement(3, "section");
        builder.OpenElement(4, "h1");
        builder.AddContent(5, $"Tag: {_tagName}");
        builder.CloseElement();

        builder.OpenComponent<PostListComponent>(6);
        builder.AddAttribute(7, nameof(PostListComponent.Posts), _posts);
        builder.CloseComponent();

        builder.CloseElement();
    }
}
